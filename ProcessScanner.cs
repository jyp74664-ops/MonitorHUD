using System.Diagnostics;

namespace MonitorHUD;

/// <summary>进程下拉里的一项。ToString 直接给 ComboBox 显示。</summary>
internal sealed class ProcEntry
{
    public int Pid { get; }
    public string Name { get; }
    public long Bytes { get; }
    public double? Fps { get; }

    public ProcEntry(int pid, string name, long bytes, double? fps = null)
    {
        Pid = pid;
        Name = name;
        Bytes = bytes;
        Fps = fps;
    }

    private string MemText => Bytes >= 1024L * 1024 * 1024
        ? $"{Bytes / 1024.0 / 1024 / 1024:0.0} GB"
        : $"{Bytes / 1024.0 / 1024:0} MB";

    public override string ToString() => Fps is { } fps
        ? $"● {Name} · {fps:0} FPS · PID {Pid}"
        : $"{Name}  ·  {MemText}  ·  PID {Pid}";
}

/// <summary>
/// 扫描当前有窗口（或内存很大）的用户进程，按工作集降序取前 N 个。
/// 系统外壳进程不能当游戏测，一律排除；浏览器保留，网页游戏也走这条路。
/// </summary>
internal static class ProcessScanner
{
    public static List<ProcEntry> Scan(int topN = 10)
    {
        var found = new List<ProcEntry>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == Environment.ProcessId) continue;
                var name = p.ProcessName;
                if (string.IsNullOrWhiteSpace(name) || ForegroundTarget.IsExcluded(name)) continue;

                bool hasWindow = p.MainWindowHandle != IntPtr.Zero;
                long bytes = 0;
                try { bytes = p.WorkingSet64; } catch { /* 进程可能已退出 */ }
                if (!hasWindow && bytes < 800L * 1024 * 1024) continue;

                found.Add(new ProcEntry(p.Id, name, bytes));
            }
            catch { /* 枚举途中进程退出是常态 */ }
            finally
            {
                try { p.Dispose(); } catch { /* 已释放 */ }
            }
        }
        return found.OrderByDescending(e => e.Bytes).Take(topN).ToList();
    }
}
