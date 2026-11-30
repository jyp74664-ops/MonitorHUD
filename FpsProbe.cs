using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MonitorHUD;

/// <summary>帧率采集状态。取不到时显示 "--"，绝不用 0 冒充。</summary>
public enum FpsProbeState
{
    Idle,           // 未勾选帧率项
    Starting,       // 正在启动采集进程
    Running,        // 正在收帧
    NoTarget,       // 没有进程在出帧 / 手动目标没出帧
    NoPermission,   // ETW trace session access denied
    MissingExe,     // 找不到随包 PresentMon.exe
    Error,          // 其它失败
}

/// <summary>
/// 用官方 PresentMon 2.6.0 控制台程序做全局 Present 采集。
///
/// 关键设计：不加 --process_id / --process_name，让 PresentMon 报出系统里所有
/// 进程的 Present 事件。CSV 每行自带 Application / ProcessID，所以"哪个是游戏"
/// 不需要猜——真正提交画面的那个进程就是。
///
/// 三条已踩过的坑：
/// 1) ETW 会话普通权限必然 access denied，必须复用托盘的「以管理员身份重新启动」。
/// 2) stdout/stderr 必须持续读，否则子进程写满 stderr 管道就死锁。
/// 3) 出帧进程会同时有好几个（浏览器、DWM、桌面合成），必须排除外壳进程并做
///    目标滞回，否则前台一变 FPS 就跳来跳去。
/// </summary>
public sealed class FpsProbe : IDisposable
{
    private sealed class ProcFrames
    {
        public string Name = "";
        public readonly Queue<double> Frames = new();
        public DateTime LastUtc;

        public double? Fps
        {
            get
            {
                if (Frames.Count == 0) return null;
                double avg = Frames.Average();
                return avg > 0 ? 1000.0 / avg : null;
            }
        }
    }

    private Process? _proc;
    private readonly object _gate = new();
    private readonly Dictionary<int, ProcFrames> _presenters = new();
    private int _colApp = -1, _colPid = -1, _colMs = -1;
    private int _selectedPid;
    private string _selectedName = "";
    private FpsProbeState _state = FpsProbeState.Idle;
    private string _detail = "";
    private DateTime _lastRetryUtc;
    private bool _disposed;

    /// <summary>勾选了「游戏帧率」才启动；不勾选时完全不碰 PresentMon。</summary>
    public bool Enabled { get; set; }

    /// <summary>手动指定的进程名。空 = 自动挑真正出帧的进程。</summary>
    public string ForcedProcessName { get; set; } = "";

    /// <summary>手动指定的 PID。&gt;0 时优先，进程退出则保持 -- 不自动换目标。</summary>
    public int ForcedPid { get; set; }

    public FpsProbeState State
    {
        get { lock (_gate) return _state; }
    }

    public string Detail
    {
        get { lock (_gate) return _detail; }
    }

    public string Target
    {
        get { lock (_gate) return _selectedName; }
    }

    /// <summary>当前目标的帧率；超过 1.5 秒无新帧返回 null。</summary>
    public double? Fps
    {
        get
        {
            lock (_gate)
            {
                if (_selectedPid == 0) return null;
                if (!_presenters.TryGetValue(_selectedPid, out var pf)) return null;
                if ((DateTime.UtcNow - pf.LastUtc).TotalSeconds > 1.5) return null;
                return pf.Fps;
            }
        }
    }

    /// <summary>当前正在出帧的进程，按 FPS 降序。给主面板下拉和状态行用。</summary>
    public List<(int pid, string name, double fps)> Presenters
    {
        get
        {
            lock (_gate) return PresentersLocked();
        }
    }

    private string ExePath => Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");

    /// <summary>每轮采样调用一次：维护采集进程生命周期，然后按出帧情况选目标。</summary>
    public void Refresh()
    {
        if (_disposed) return;
        if (!Enabled)
        {
            Stop("未启用");
            return;
        }

        lock (_gate)
        {
            if (_state == FpsProbeState.NoPermission &&
                (DateTime.UtcNow - _lastRetryUtc).TotalSeconds < 10)
                return;   // 权限失败冷却，避免每秒启停进程

            if (_proc is null || _proc.HasExited) StartLocked();

            PruneLocked();
            var list = PresentersLocked();
            if (list.Count == 0)
            {
                _selectedPid = 0;
                _selectedName = "";
                SetStateLocked(FpsProbeState.NoTarget, "等待任何进程提交 D3D / DXGI 画面");
                return;
            }

            int chosen;
            string chosenName;
            var forcedName = ForcedProcessName.Trim();
            if (ForcedPid > 0)
            {
                // 手动目标钉死：它不出帧就显示 --，不偷偷切到浏览器
                var hit = list.FirstOrDefault(x => x.pid == ForcedPid);
                chosen = hit.pid != 0 ? hit.pid : ForcedPid;
                chosenName = hit.pid != 0 ? hit.name : (forcedName.Length > 0 ? forcedName : $"PID {ForcedPid}");
            }
            else if (forcedName.Length > 0)
            {
                var hit = list.FirstOrDefault(x =>
                    string.Equals(x.name, forcedName, StringComparison.OrdinalIgnoreCase));
                chosen = hit.pid != 0 ? hit.pid : 0;
                chosenName = hit.pid != 0 ? hit.name : forcedName;
            }
            else
            {
                // 前台进程只要也在出帧，就优先它——你正在看的就是要测的
                var fg = ForegroundTarget.Get();
                var fgHit = fg is null ? default : list.FirstOrDefault(x => x.pid == fg.Value.pid);
                if (fgHit.pid != 0)
                {
                    chosen = fgHit.pid;
                    chosenName = fgHit.name;
                }
                else
                {
                    // 滞回：当前目标还在出帧且不低于最优的 80% 就不切，防止抖动
                    var best = list[0];
                    var cur = _selectedPid == 0 ? default : list.FirstOrDefault(x => x.pid == _selectedPid);
                    if (cur.pid != 0 && cur.fps >= best.fps * 0.8)
                    {
                        chosen = cur.pid;
                        chosenName = cur.name;
                    }
                    else
                    {
                        chosen = best.pid;
                        chosenName = best.name;
                    }
                }
            }

            _selectedPid = chosen;
            _selectedName = chosenName;
            if (chosen == 0)
                SetStateLocked(FpsProbeState.NoTarget, $"目标 {chosenName} 暂未出帧");
            else
                SetStateLocked(FpsProbeState.Running, $"跟踪 {chosenName}（全局 Present 识别）");
        }
    }

    private List<(int pid, string name, double fps)> PresentersLocked()
    {
        var now = DateTime.UtcNow;
        var result = new List<(int, string, double)>();
        foreach (var kv in _presenters)
        {
            if ((now - kv.Value.LastUtc).TotalSeconds > 3) continue;
            if (ForegroundTarget.IsExcluded(kv.Value.Name)) continue;
            var fps = kv.Value.Fps;
            if (fps is null or <= 0 or >= 10000) continue;
            result.Add((kv.Key, kv.Value.Name, fps.Value));
        }
        result.Sort((a, b) => b.Item3.CompareTo(a.Item3));
        return result;
    }

    private void PruneLocked()
    {
        var now = DateTime.UtcNow;
        var dead = _presenters.Where(kv => (now - kv.Value.LastUtc).TotalSeconds > 4)
                              .Select(kv => kv.Key).ToList();
        foreach (var pid in dead) _presenters.Remove(pid);
    }

    private void StartLocked()
    {
        if (!File.Exists(ExePath))
        {
            SetStateLocked(FpsProbeState.MissingExe,
                "找不到 PresentMon.exe（需与 MonitorHUD.exe 放在同一目录）");
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // 不加进程过滤：全局采集，靠 CSV 自带的 Application / ProcessID 区分谁在出帧
        psi.ArgumentList.Add("--output_stdout");
        psi.ArgumentList.Add("--no_console_stats");
        psi.ArgumentList.Add("--session_name");
        psi.ArgumentList.Add("MonitorHUD");
        psi.ArgumentList.Add("--stop_existing_session");

        try
        {
            var p = Process.Start(psi);
            if (p is null) throw new InvalidOperationException("Process.Start 返回 null");

            p.OutputDataReceived += OnOutput;
            p.ErrorDataReceived += OnError;
            p.Exited += (_, _) =>
            {
                lock (_gate)
                {
                    if (_state == FpsProbeState.Running)
                        SetStateLocked(FpsProbeState.NoTarget, "PresentMon 采集已停止");
                }
            };
            p.EnableRaisingEvents = true;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();   // stderr 不读会死锁

            _proc = p;
            _colApp = _colPid = _colMs = -1;
            _presenters.Clear();
            _lastRetryUtc = DateTime.UtcNow;
            SetStateLocked(FpsProbeState.Starting, "正在连接全局 Present 流…");
        }
        catch (Exception ex)
        {
            _lastRetryUtc = DateTime.UtcNow;
            SetStateLocked(FpsProbeState.Error, ex.Message);
        }
    }

    private void OnOutput(object? sender, DataReceivedEventArgs e)
    {
        var line = e.Data;
        if (string.IsNullOrWhiteSpace(line)) return;
        line = line.TrimStart('\uFEFF').Trim();

        lock (_gate)
        {
            if (_colMs < 0)
            {
                if (!line.StartsWith("Application,", StringComparison.Ordinal)) return;
                var head = line.Split(',');
                for (int i = 0; i < head.Length; i++)
                {
                    var h = head[i].Trim();
                    if (string.Equals(h, "Application", StringComparison.OrdinalIgnoreCase)) _colApp = i;
                    else if (string.Equals(h, "ProcessID", StringComparison.OrdinalIgnoreCase)) _colPid = i;
                    else if (string.Equals(h, "MsBetweenPresents", StringComparison.OrdinalIgnoreCase)) _colMs = i;
                }
                if (_colApp < 0 || _colPid < 0 || _colMs < 0)
                    SetStateLocked(FpsProbeState.Error, "CSV 缺少 Application / ProcessID / MsBetweenPresents 列");
                return;
            }

            var parts = line.Split(',');
            if (parts.Length <= Math.Max(_colApp, Math.Max(_colPid, _colMs))) return;
            if (!int.TryParse(parts[_colPid].Trim(), out int pid) || pid <= 0) return;
            if (!double.TryParse(parts[_colMs].Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double ms)) return;
            if (ms <= 0 || ms > 1000) return;   // 低于 1 FPS 或异常值不采

            var name = parts[_colApp].Trim();
            if (name.Length == 0) return;
            if (!_presenters.TryGetValue(pid, out var pf))
            {
                pf = new ProcFrames();
                _presenters[pid] = pf;
            }
            pf.Name = name;
            pf.Frames.Enqueue(ms);
            while (pf.Frames.Count > 60) pf.Frames.Dequeue();
            pf.LastUtc = DateTime.UtcNow;
            if (_state == FpsProbeState.Starting)
                SetStateLocked(FpsProbeState.Running, "全局 Present 流已连接");
        }
    }

    private void OnError(object? sender, DataReceivedEventArgs e)
    {
        var line = e.Data;
        if (string.IsNullOrWhiteSpace(line)) return;
        if (!line.Contains("access denied", StringComparison.OrdinalIgnoreCase)) return;

        lock (_gate)
        {
            _lastRetryUtc = DateTime.UtcNow;
            SetStateLocked(FpsProbeState.NoPermission,
                "帧率采集需要管理员权限：托盘 → 以管理员身份重新启动");
        }
        Stop("权限不足");
    }

    private void SetStateLocked(FpsProbeState state, string detail)
    {
        _state = state;
        _detail = detail;
    }

    private void Stop(string reason)
    {
        Process? p;
        lock (_gate)
        {
            p = _proc;
            _proc = null;
            _presenters.Clear();
            _selectedPid = 0;
            _selectedName = "";
            if (_state != FpsProbeState.NoPermission) SetStateLocked(FpsProbeState.Idle, reason);
        }
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(); } catch { /* 已退出 */ }
        try { p.Dispose(); } catch { /* 句柄已释放 */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop("释放");
    }
}

/// <summary>
/// 取前台窗口所属进程。HUD 是 WS_EX_NOACTIVATE，不会抢前台。
/// Excluded 同时供进程扫描器使用，避免两处名单漂移。
/// </summary>
internal static class ForegroundTarget
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    internal static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "shellexperiencehost", "searchhost", "searchapp",
        "startmenuexperiencehost", "applicationframehost", "lockapp", "logonui",
        "systemsettings", "taskmgr", "powershell", "pwsh", "cmd", "conhost",
        "windows_terminal", "windows-terminal", "monitorhud", "presentmon",
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "svchost", "fontdrvhost", "audiodg", "spoolsv", "nvcontainer",
        "nvidiaweb", "rtkauduservice", "textinputhost", "widgetservice",
    };

    public static bool IsExcluded(string name) => Excluded.Contains(name);

    public static (int pid, string name)? Get()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || (int)pid == Environment.ProcessId) return null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (p.HasExited) return null;
            var name = p.ProcessName;
            if (IsExcluded(name)) return null;
            return ((int)pid, name);
        }
        catch { return null; }
    }
}
