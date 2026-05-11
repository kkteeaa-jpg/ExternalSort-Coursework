using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public class NaturalMergeSorter : ExternalSorter
{
    private const int StreamBuffer = 1 << 17;

    public override string MethodName => "Природне злиття";

    public override async Task Sort(string inputFile, string outputFile,
        IProgress<(int Pct, string Msg)> progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            ResetCounters();
            var sw   = Stopwatch.StartNew();
            string t1 = outputFile + ".nm1.tmp";
            string t2 = outputFile + ".nm2.tmp";

            try
            {
                File.Copy(inputFile, outputFile, overwrite: true);

                int runCount;
                int estPasses = 1;
                bool isFirstPass = true;

                do
                {
                    ct.ThrowIfCancellationRequested();

                    runCount = Distribute(outputFile, t1, t2, ct);
                    
                    if (isFirstPass)
                    {
                        estPasses = 1 + (runCount > 1 ? (int)Math.Ceiling(Math.Log(runCount, 2)) : 0);
                        isFirstPass = false;
                    }
                    
                    PassCount++;
                    int pct = Math.Min(99, PassCount * 100 / Math.Max(1, estPasses));
                    progress?.Report((pct, $"[Природне злиття] Прохід {PassCount} (розподіл): {runCount} серій"));

                    if (runCount <= 1)
                    {
                        if (File.Exists(t1))
                            File.Copy(t1, outputFile, overwrite: true);
                        break;
                    }

                    int merged = Merge(t1, t2, outputFile, ct);
                    MergeCount += merged;
                    PassCount++;
                    
                    pct = Math.Min(99, PassCount * 100 / Math.Max(1, estPasses));
                    progress?.Report((pct, $"[Природне злиття] Прохід {PassCount} (злиття): {merged} операцій злиття"));

                } while (runCount > 1);

                sw.Stop();
                ElapsedTime = sw.Elapsed;
                progress?.Report((100, $"[Природне злиття] Завершено: {ElapsedTime.TotalSeconds:F3} с | Проходів: {PassCount} | Злиттів: {MergeCount}"));
            }
            catch (OperationCanceledException)
            {
                progress?.Report((100, "[Природне злиття] Операцію скасовано."));
                throw;
            }
            catch (Exception ex)
            {
                progress?.Report((0, $"[Природне злиття] Помилка: {ex.Message}"));
                throw;
            }
            finally
            {
                if (ElapsedTime == TimeSpan.Zero) ElapsedTime = sw.Elapsed;
                TryDelete(t1);
                TryDelete(t2);
            }
        }, ct);
    }

    private static int Distribute(string source, string dest1, string dest2, CancellationToken ct)
    {
        int runCount = 0;

        using var src = OpenRead(source);
        using var d1  = OpenWrite(dest1);
        using var d2  = OpenWrite(dest2);

        long len = src.BaseStream.Length;
        if (len < 4) return 0;

        BinaryWriter cur = d1, oth = d2;
        int prev = src.ReadInt32();
        cur.Write(prev);
        runCount = 1;

        while (src.BaseStream.Position < len)
        {
            ct.ThrowIfCancellationRequested();
            int val = src.ReadInt32();

            if (val < prev)
            {
                runCount++;
                (cur, oth) = (oth, cur);
            }

            cur.Write(val);
            prev = val;
        }

        return runCount;
    }

    private static int Merge(string src1, string src2, string dest, CancellationToken ct)
    {
        int mergeOps = 0;

        using var s1  = OpenRead(src1);
        using var s2  = OpenRead(src2);
        using var dst = OpenWrite(dest);

        long len1 = s1.BaseStream.Length;
        long len2 = s2.BaseStream.Length;

        int? v1 = len1 >= 4 ? s1.ReadInt32() : null;
        int? v2 = len2 >= 4 ? s2.ReadInt32() : null;

        while (v1.HasValue || v2.HasValue)
        {
            ct.ThrowIfCancellationRequested();
            mergeOps++;

            bool r1 = v1.HasValue;
            bool r2 = v2.HasValue;
            int  p1 = int.MinValue, p2 = int.MinValue; 

            while (r1 || r2)
            {
                if (r1 && r2)
                {
                    if (v1!.Value <= v2!.Value)
                    {
                        dst.Write(v1.Value);
                        p1 = v1.Value;
                        v1 = AdvanceRun(s1, len1, p1, ref r1);
                    }
                    else
                    {
                        dst.Write(v2!.Value);
                        p2 = v2.Value;
                        v2 = AdvanceRun(s2, len2, p2, ref r2);
                    }
                }
                else if (r1)
                {
                    dst.Write(v1!.Value);
                    p1 = v1.Value;
                    v1 = AdvanceRun(s1, len1, p1, ref r1);
                }
                else
                {
                    dst.Write(v2!.Value);
                    p2 = v2!.Value;
                    v2 = AdvanceRun(s2, len2, p2, ref r2);
                }
            }
        }

        return mergeOps;
    }

    private static int? AdvanceRun(BinaryReader reader, long length, int prev, ref bool inRun)
    {
        if (reader.BaseStream.Position >= length)
        {
            inRun = false;
            return null;
        }

        int next = reader.ReadInt32();
        if (next < prev)
        {
            inRun = false; 
            return next;
        }

        return next;
    }

    private static BinaryReader OpenRead(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, StreamBuffer));

    private static BinaryWriter OpenWrite(string path) =>
        new(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, StreamBuffer));
}
