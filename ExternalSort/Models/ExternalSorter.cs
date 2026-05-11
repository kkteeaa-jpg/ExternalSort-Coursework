using System;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public abstract class ExternalSorter
{
    public int PassCount { get; protected set; }

    public int MergeCount { get; protected set; }

    public TimeSpan ElapsedTime { get; protected set; }

    public abstract string MethodName { get; }

    public abstract Task Sort(string inputFile, string outputFile,
        IProgress<(int Pct, string Msg)> progress, CancellationToken ct);

    protected void ResetCounters()
    {
        PassCount  = 0;
        MergeCount = 0;
        ElapsedTime = TimeSpan.Zero;
    }

    protected static void TryDelete(string path)
    {
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        catch { }
    }
}
