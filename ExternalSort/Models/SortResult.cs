using System;

namespace ExternalSort.Models;

public class SortResult
{
    public string MethodName { get; set; } = string.Empty;

    public TimeSpan ElapsedTime { get; set; }

    public int PassCount { get; set; }

    public int MergeCount { get; set; }

    public string OutputFile { get; set; } = string.Empty;

    public double ElapsedSeconds => ElapsedTime.TotalSeconds;

    public double ElapsedMilliseconds => ElapsedTime.TotalMilliseconds;

    public override string ToString() =>
        $"Метод: {MethodName,-40} | Час: {ElapsedMilliseconds,8:F1} мс | Проходів: {PassCount,-5} | Злиттів: {MergeCount,-8}";
}
