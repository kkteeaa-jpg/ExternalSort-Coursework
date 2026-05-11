using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalSort.Models;

public class SortTester
{
    private readonly string _inputFile;
    public SortTester(string inputFile) { _inputFile = inputFile; }

    public async Task<List<SortResult>> RunAllAsync(
        IEnumerable<ExternalSorter> sorters,
        string outputDir,
        IProgress<(int Pct, string Msg)>? progress,
        CancellationToken ct)
    {
        var results = new List<SortResult>();
        if (!File.Exists(_inputFile)) throw new FileNotFoundException($"Файл не знайдено: '{_inputFile}'");
        Directory.CreateDirectory(outputDir);

        foreach (var sorter in sorters)
        {
            ct.ThrowIfCancellationRequested();
            string outFile = Path.Combine(outputDir, $"sorted_{sorter.MethodName.Replace(" ", "_").Replace("(", "").Replace(")", "")}.bin");
            progress?.Report((0, $"\n=== Запуск: {sorter.MethodName} ==="));
            try
            {
                await sorter.Sort(_inputFile, outFile, progress!, ct);
                results.Add(new SortResult { MethodName = sorter.MethodName, ElapsedTime = sorter.ElapsedTime, PassCount = sorter.PassCount, MergeCount = sorter.MergeCount, OutputFile = outFile });
            }
            catch (OperationCanceledException) { progress?.Report((100, $"[{sorter.MethodName}] Скасовано.")); throw; }
            catch (Exception ex) { progress?.Report((0, $"[{sorter.MethodName}] Помилка: {ex.Message}")); }
        }
        return results;
    }

    public static async Task<bool> VerifyAsync(string filePath, IProgress<(int Percent, string Status)> progress, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            if (!File.Exists(filePath)) throw new FileNotFoundException($"Файл для перевірки не знайдено: '{filePath}'");
            using var r = new BinaryReader(new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None, 1 << 17));
            long len = r.BaseStream.Length; long count = len / 4;
            if (count < 2) { progress?.Report((100, "Файл містить менше 2 елементів.")); return true; }

            int prev = r.ReadInt32(); long idx = 1; int lastPct = 0;
            while (r.BaseStream.Position < len)
            {
                ct.ThrowIfCancellationRequested();
                int cur = r.ReadInt32();
                if (cur < prev) { progress?.Report((100, $"ПОМИЛКА: порушення порядку: {prev} > {cur}")); return false; }
                prev = cur; idx++;
                int pct = (int)(idx * 100L / count);
                if (pct > lastPct) { lastPct = pct; if (pct % 5 == 0) progress?.Report((pct, $"Перевірка: {idx:N0} / {count:N0} ({pct}%)...")); }
            }
            progress?.Report((100, $"Файл відсортовано правильно! Перевірено {count:N0} елементів."));
            return true;
        }, ct);
    }
}
