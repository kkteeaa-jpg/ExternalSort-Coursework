using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public class BalancedMergeSorter : ExternalSorter
{
    private readonly int K;             
    private const int StreamBuffer = 1 << 17;   

    public BalancedMergeSorter(int k = 4)
    {
        if (k < 2 || k > 64) throw new ArgumentOutOfRangeException(nameof(k), "Кількість шляхів K має бути в діапазоні від 2 до 64.");
        K = k;
    }

    public override string MethodName => $"Збалансоване {K}-шляхове злиття";

    public override async Task Sort(string inputFile, string outputFile, IProgress<(int Pct, string Msg)> progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            ResetCounters();
            var sw = Stopwatch.StartNew();

            string[] setA = new string[K];
            string[] setB = new string[K];
            for (int i = 0; i < K; i++) { setA[i] = outputFile + $".bm_a{i}.tmp"; setB[i] = outputFile + $".bm_b{i}.tmp"; }

            try
            {
                string[] src = setA; string[] dst = setB;
                int totalRuns = DistributeInitial(inputFile, src, ct);
                
                if (totalRuns == 0)
                {
                    File.WriteAllBytes(outputFile, Array.Empty<byte>());
                    sw.Stop(); ElapsedTime = sw.Elapsed;
                    progress?.Report((100, "[Збалансоване злиття] Порожній файл — нічого сортувати."));
                    return;
                }
                
                PassCount++;
                
                int estPasses = 1 + (totalRuns > 1 ? (int)Math.Ceiling(Math.Log(totalRuns, K)) : 0);
                int pct = Math.Min(99, PassCount * 100 / Math.Max(1, estPasses));

                progress?.Report((pct, $"[Збалансоване злиття] Прохід {PassCount} (розподіл): {totalRuns} серій → {K} файлів"));

                while (totalRuns > 1)
                {
                    ct.ThrowIfCancellationRequested();
                    int mergedRuns = KWayMergePass(src, dst, ct, out int ops);
                    MergeCount += ops; PassCount++;
                    pct = Math.Min(99, PassCount * 100 / Math.Max(1, estPasses));
                    progress?.Report((pct, $"[Збалансоване злиття] Прохід {PassCount}: {ops} злиттів → {mergedRuns} серій залишилось"));
                    totalRuns = mergedRuns; (src, dst) = (dst, src);
                }

                string resultFile = src[0];
                for (int i = 0; i < K; i++) if (File.Exists(src[i]) && new FileInfo(src[i]).Length > 0) { resultFile = src[i]; break; }
                File.Copy(resultFile, outputFile, overwrite: true);

                sw.Stop(); ElapsedTime = sw.Elapsed;
                progress?.Report((100, $"[Збалансоване злиття] Завершено: {ElapsedTime.TotalMilliseconds:F0} мс | Проходів: {PassCount} | Злиттів: {MergeCount}"));
            }
            catch (OperationCanceledException) { progress?.Report((100, "[Збалансоване злиття] Операцію скасовано.")); throw; }
            catch (Exception ex) { progress?.Report((0, $"[Збалансоване злиття] Помилка: {ex.Message}")); throw; }
            finally { if (ElapsedTime == TimeSpan.Zero) ElapsedTime = sw.Elapsed; foreach (var f in setA) TryDelete(f); foreach (var f in setB) TryDelete(f); }
        }, ct);
    }

    private int DistributeInitial(string source, string[] targets, CancellationToken ct)
    {
        var writers = new BinaryWriter[K];
        for (int i = 0; i < K; i++) writers[i] = new BinaryWriter(new FileStream(targets[i], FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer));
        int runCount = 0;
        try
        {
            using var src = new BinaryReader(new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer));
            long len = src.BaseStream.Length; if (len < 4) return 0;
            int prev = src.ReadInt32(), idx  = 0; writers[idx].Write(prev); runCount = 1;
            while (src.BaseStream.Position < len)
            {
                ct.ThrowIfCancellationRequested(); int val = src.ReadInt32();
                if (val < prev) { runCount++; idx = (idx + 1) % K; }
                writers[idx].Write(val); prev = val;
            }
        }
        finally { foreach (var w in writers) w.Dispose(); }
        return runCount;
    }

    private int KWayMergePass(string[] src, string[] dst, CancellationToken ct, out int mergeOps)
    {
        mergeOps  = 0; int outRuns = 0;
        var readers = new BinaryReader[K]; long[] lens = new long[K]; int?[] bufs = new int?[K];
        for (int i = 0; i < K; i++) { readers[i] = new BinaryReader(new FileStream(src[i], FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer)); lens[i] = readers[i].BaseStream.Length; bufs[i] = lens[i] >= 4 ? readers[i].ReadInt32() : null; }
        var writers = new BinaryWriter[K];
        for (int i = 0; i < K; i++) writers[i] = new BinaryWriter(new FileStream(dst[i], FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer));
        int outIdx = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                bool anyData = false; for (int i = 0; i < K; i++) if (bufs[i].HasValue) { anyData = true; break; }
                if (!anyData) break;
                bool[] inRun = new bool[K]; for (int i = 0; i < K; i++) inRun[i] = bufs[i].HasValue;
                mergeOps++; outRuns++;
                while (true)
                {
                    int minIdx = -1;
                    for (int i = 0; i < K; i++) { if (!inRun[i]) continue; if (minIdx < 0 || bufs[i]!.Value < bufs[minIdx]!.Value) minIdx = i; }
                    if (minIdx < 0) break;
                    int minVal = bufs[minIdx]!.Value; writers[outIdx].Write(minVal);
                    if (readers[minIdx].BaseStream.Position < lens[minIdx]) {
                        int next = readers[minIdx].ReadInt32();
                        if (next < minVal) { bufs[minIdx] = next; inRun[minIdx] = false; } else bufs[minIdx] = next;
                    } else { bufs[minIdx] = null; inRun[minIdx] = false; }
                }
                outIdx = (outIdx + 1) % K;
            }
        }
        finally { for (int i = 0; i < K; i++) readers[i].Dispose(); for (int i = 0; i < K; i++) writers[i].Dispose(); }
        return outRuns;
    }
}
