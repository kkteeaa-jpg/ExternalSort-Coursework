using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public class PolyphaseSorter : ExternalSorter
{
    private const int StreamBuffer = 1 << 17;
    private const int MergeBuffer  = 1 << 20;

    public override string MethodName => "Багатофазне сортування";

    public override async Task Sort(string inputFile, string outputFile, IProgress<(int Pct, string Msg)> progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            ResetCounters();
            var sw = Stopwatch.StartNew();
            string[] tapes = new string[3];
            for (int i = 0; i < 3; i++) tapes[i] = outputFile + $".ph{i}.tmp";

            try
            {
                int totalRuns = CountRuns(inputFile, ct);
                var (f0, f1, levels) = GetFibonacciPair(totalRuns);
                int dummiesCount = (f0 + f1) - totalRuns;
                int dummies0 = Math.Max(0, f0 - Math.Min(f0, totalRuns));
                int dummies1 = dummiesCount - dummies0;

                DistributeToTwoFiles(inputFile, tapes[0], tapes[1], Math.Min(f0, totalRuns), ct);
                File.WriteAllBytes(tapes[2], Array.Empty<byte>());

                int[] rc = { f0, f1, 0 }; 
                int[] dummy = { dummies0, dummies1, 0 };
                long[] pos = { 0, 0, 0 };
                PassCount++;

                int estPasses = levels + 1;

                while (CountNonEmpty(rc) > 1)
                {
                    ct.ThrowIfCancellationRequested();
                    int outIdx = FindMinIdx(rc); 
                    int in0 = (outIdx + 1) % 3; 
                    int in1 = (outIdx + 2) % 3;
                    
                    int toMerge = Math.Min(rc[in0], rc[in1]);
                    if (toMerge <= 0) break;

                    int ops = MergeRunsWithDummy(tapes[in0], tapes[in1], tapes[outIdx],
                        ref pos[in0], ref pos[in1], toMerge, in0, in1, outIdx, dummy, ct);
                        
                    MergeCount += ops; 
                    PassCount++;
                    rc[outIdx] += toMerge; 
                    rc[in0] -= toMerge; 
                    rc[in1] -= toMerge;
                    
                    if (rc[in0] == 0) pos[in0] = 0;
                    if (rc[in1] == 0) pos[in1] = 0;
                    pos[outIdx] = 0;

                    int pct = Math.Min(99, PassCount * 100 / estPasses);
                    progress?.Report((pct, $"[Багатофазне] Прохід {PassCount}: злито {ops} серій. Залишок: [{rc[0]}, {rc[1]}, {rc[2]}]"));
                }

                int finalIdx = 0; 
                for (int i = 0; i < 3; i++) if (rc[i] > 0) { finalIdx = i; break; }
                File.Copy(tapes[finalIdx], outputFile, overwrite: true);

                sw.Stop(); ElapsedTime = sw.Elapsed;
                progress?.Report((100, $"[Багатофазне] Завершено: {ElapsedTime.TotalMilliseconds:F0} мс | Проходів: {PassCount}"));
            }
            catch (Exception ex) { progress?.Report((0, $"[Багатофазне] Помилка: {ex.Message}")); throw; }
            finally { if (ElapsedTime == TimeSpan.Zero) ElapsedTime = sw.Elapsed; foreach (var t in tapes) TryDelete(t); }
        }, ct);
    }

    private static int MergeRunsWithDummy(string src0, string src1, string dest,
        ref long pos0, ref long pos1, int mergeCount, 
        int idx0, int idx1, int idxOut, int[] dummy, CancellationToken ct)
    {
        int ops = 0;

        var fs0 = new FileStream(src0, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer);
        var fs1 = new FileStream(src1, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer);
        fs0.Position = pos0; fs1.Position = pos1;

        using var buf0 = new BufferedStream(fs0, MergeBuffer);
        using var buf1 = new BufferedStream(fs1, MergeBuffer);
        using var wr   = new BinaryWriter(new BufferedStream(new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer), MergeBuffer));

        using var r0 = new BinaryReader(buf0, System.Text.Encoding.UTF8, leaveOpen: true);
        using var r1 = new BinaryReader(buf1, System.Text.Encoding.UTF8, leaveOpen: true);

        long len0 = fs0.Length; long len1 = fs1.Length;
        int? v0 = buf0.Position < len0 ? r0.ReadInt32() : null;
        int? v1 = buf1.Position < len1 ? r1.ReadInt32() : null;

        for (int m = 0; m < mergeCount; m++)
        {
            ct.ThrowIfCancellationRequested();
            ops++;

            bool d0 = dummy[idx0] > 0;
            bool d1 = dummy[idx1] > 0;

            if (d0 && d1) { dummy[idx0]--; dummy[idx1]--; dummy[idxOut]++; continue; }
            if (d0) { dummy[idx0]--; bool a1 = v1.HasValue; while (a1) { wr.Write(v1!.Value); v1 = NextInRun(r1, len1, v1.Value, ref a1); } continue; }
            if (d1) { dummy[idx1]--; bool a0 = v0.HasValue; while (a0) { wr.Write(v0!.Value); v0 = NextInRun(r0, len0, v0.Value, ref a0); } continue; }

            bool active0 = v0.HasValue, active1 = v1.HasValue;
            while (active0 || active1)
            {
                if (active0 && active1) {
                    if (v0!.Value <= v1!.Value) { wr.Write(v0.Value); v0 = NextInRun(r0, len0, v0.Value, ref active0); }
                    else { wr.Write(v1!.Value); v1 = NextInRun(r1, len1, v1.Value, ref active1); }
                }
                else if (active0) { wr.Write(v0!.Value); v0 = NextInRun(r0, len0, v0.Value, ref active0); }
                else { wr.Write(v1!.Value); v1 = NextInRun(r1, len1, v1.Value, ref active1); }
            }
        }
        pos0 = v0.HasValue ? buf0.Position - 4 : buf0.Position;
        pos1 = v1.HasValue ? buf1.Position - 4 : buf1.Position;
        return ops;
    }

    private static int? NextInRun(BinaryReader r, long length, int prev, ref bool active)
    {
        if (r.BaseStream.Position >= length) { active = false; return null; }
        int next = r.ReadInt32(); if (next < prev) { active = false; return next; } return next;
    }

    private static int CountRuns(string path, CancellationToken ct)
    {
        using var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer));
        long len = r.BaseStream.Length; if (len < 4) return 0;
        int runs = 1, prev = r.ReadInt32();
        while (r.BaseStream.Position < len) { ct.ThrowIfCancellationRequested(); int val = r.ReadInt32(); if (val < prev) runs++; prev = val; }
        return runs;
    }

    private static (int f0, int f1, int levels) GetFibonacciPair(int totalRuns)
    {
        if (totalRuns <= 1) return (1, 0, 1);
        int a = 1, b = 1, levels = 1;
        while (a + b < totalRuns) { int next = a + b; a = b; b = next; levels++; }
        return (b, a, levels);
    }

    private static void DistributeToTwoFiles(string source, string dest0, string dest1, int count0, CancellationToken ct)
    {
        using var src = new BinaryReader(new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer));
        using var wr0 = new BinaryWriter(new FileStream(dest0, FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer));
        using var wr1 = new BinaryWriter(new FileStream(dest1, FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer));
        long len = src.BaseStream.Length; if (len < 4) return;
        int prev = src.ReadInt32(), runs = 0; bool toFirst = true; wr0.Write(prev);
        while (src.BaseStream.Position < len) {
            ct.ThrowIfCancellationRequested(); int val = src.ReadInt32();
            if (val < prev) { runs++; if (runs >= count0) toFirst = false; }
            if (toFirst) wr0.Write(val); else wr1.Write(val); prev = val;
        }
    }

    private static int FindMinIdx(int[] arr) { int idx = 0; for (int i = 1; i < arr.Length; i++) if (arr[i] < arr[idx]) idx = i; return idx; }
    private static int CountNonEmpty(int[] arr) { int n = 0; foreach (var x in arr) if (x > 0) n++; return n; }
}
