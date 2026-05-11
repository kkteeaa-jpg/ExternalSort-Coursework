using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public static class FileGenerator
{
    private const int WriteBufferInts = 1 << 16;

    public static async Task GenerateAsync(string filePath, long count, IProgress<(int Percent, string Status)> progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            var rng = new Random();
            var buffer = new int[WriteBufferInts];
            var bytes = new byte[WriteBufferInts * sizeof(int)];
            long written = 0;

            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, WriteBufferInts * sizeof(int));
            
            var lastReport = Stopwatch.StartNew();
            int lastPct = -1;

            try
            {
                while (written < count)
                {
                    ct.ThrowIfCancellationRequested();

                    int batch = (int)Math.Min(WriteBufferInts, count - written);
                    for (int i = 0; i < batch; i++) buffer[i] = rng.Next(int.MinValue, int.MaxValue);
                    
                    Buffer.BlockCopy(buffer, 0, bytes, 0, batch * sizeof(int));
                    fs.Write(bytes, 0, batch * sizeof(int));

                    written += batch;
                    int pct = (int)(written * 100L / count);

                    if (pct != lastPct && lastReport.ElapsedMilliseconds >= 100)
                    {
                        progress?.Report((pct, $"Записано {written:N0} / {count:N0} ({pct}%)"));
                        lastPct = pct;
                        lastReport.Restart();
                    }
                }
                progress?.Report((100, $"Готово! Створено {count:N0} чисел."));
            }
            catch (OperationCanceledException)
            {
                fs.Dispose();
                if (File.Exists(filePath)) try { File.Delete(filePath); } catch { }
                throw;
            }
        }, ct);
    }
}
