using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ExternalSort.Models;
using SysPath = System.IO.Path;

namespace ExternalSort.Views;

public partial class MainWindow : Window
{
    private string _dataFile = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "external_sort_data.bin");
    private string _outputDir = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ExternalSortOutput");

    private CancellationTokenSource? _genCts;
    private CancellationTokenSource? _sortCts;
    private CancellationTokenSource? _verifyCts;

    public ObservableCollection<SortResult> Results { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        ResultGrid.ItemsSource = Results;
        GenStatus.Text = $"Файл: {_dataFile}";

        this.SizeChanged += (_, _) => { if (Results.Any()) DrawChart(); };

        HelpText.Text =
            "╔══════════════════════════════════════════════════════════════╗\n" +
            "║                 ЗОВНІШНЄ СОРТУВАННЯ МАСИВІВ                  ║\n" +
            "╠══════════════════════════════════════════════════════════════╣\n" +
            "║                                                              ║\n" +
            "║  Дисципліна : Основи програмування                           ║\n" +
            "║  Тип роботи : Курсова робота                                 ║\n" +
            "║  Варіант    : 7                                              ║\n" +
            "║                                                              ║\n" +
            "╠══════════════════════════════════════════════════════════════╣\n" +
            "║  РЕАЛІЗОВАНІ МЕТОДИ ЗОВНІШНЬОГО СОРТУВАННЯ:                  ║\n" +
            "║                                                              ║\n" +
            "║   1. Природне злиття  (Natural Merge Sort)                   ║\n" +
            "║   2. Збалансоване K-шляхове злиття  (K-Way Balanced Merge)   ║\n" +
            "║   3. Багатофазне сортування  (Polyphase Sort)                ║\n" +
            "║                                                              ║\n" +
            "╠══════════════════════════════════════════════════════════════╣\n" +
            "║  Вхідні дані  : бінарний файл int32, ≥ 10 000 000 чисел      ║\n" +
            "║  Вихідні дані : відсортований бінарний файл                  ║\n" +
            "╚══════════════════════════════════════════════════════════════╝";
    }

    private async void OnGenerate(object? sender, RoutedEventArgs e)
    {
        long count = (long)(CountInput.Value ?? 10000000);

        _genCts?.Dispose();
        _genCts = new CancellationTokenSource();
        SetGenUI(true);
        try
        {
            var prog = new Progress<(int Pct, string Msg)>(t => { GenProgress.Value = t.Pct; GenStatus.Text = t.Msg; });
            await FileGenerator.GenerateAsync(_dataFile, count, prog, _genCts.Token);
            Log($"Згенеровано {count:N0} елементів у файл.");
        }
        catch (OperationCanceledException) { Log("Генерацію скасовано."); }
        catch (Exception ex) { Log($"Помилка: {ex.Message}"); }
        finally { SetGenUI(false); _genCts?.Dispose(); _genCts = null; }
    }

    private void OnCancelGenerate(object? sender, RoutedEventArgs e) => _genCts?.Cancel();
    private void SetGenUI(bool running) { BtnGenerate.IsEnabled = !running; BtnCancelGen.IsEnabled = running; }

    private async void OnSort(object? sender, RoutedEventArgs e)
    {
        if (!File.Exists(_dataFile)) { Log("Спочатку згенеруйте файл даних!"); return; }

        long size = new FileInfo(_dataFile).Length;
        if (size == 0 || size % 4 != 0) { Log("Помилка: файл пошкоджений або порожній."); return; }

        int k = (int)(WaysInput.Value ?? 4);
        var sorters = new List<ExternalSorter>();
        if (ChkNatural.IsChecked == true) sorters.Add(new NaturalMergeSorter());
        if (ChkBalanced.IsChecked == true) sorters.Add(new BalancedMergeSorter(k));
        if (ChkPolyphase.IsChecked == true) sorters.Add(new PolyphaseSorter());
        if (sorters.Count == 0) { Log("Оберіть хоча б один метод сортування!"); return; }

        _sortCts?.Dispose();
        _sortCts = new CancellationTokenSource();
        SetSortUI(true);
        Results.Clear();

        var tester = new SortTester(_dataFile);
        var prog = new Progress<(int Pct, string Msg)>(t => {
            SortProgress.Value = t.Pct;
            LogBox.Text += t.Msg + Environment.NewLine;
            LogBox.CaretIndex = int.MaxValue;
        });

        try
        {
            var res = await tester.RunAllAsync(sorters, _outputDir, prog, _sortCts.Token);
            foreach (var r in res) Results.Add(r);
            ResultGrid.ItemsSource = null;
            ResultGrid.ItemsSource = Results;
            DrawChart();
        }
        catch (OperationCanceledException) { Log("Сортування скасовано."); }
        catch (Exception ex) { Log($"Помилка: {ex.Message}"); }
        finally { SetSortUI(false); _sortCts?.Dispose(); _sortCts = null; }
    }

    private void OnCancelSort(object? sender, RoutedEventArgs e) => _sortCts?.Cancel();
    private void SetSortUI(bool running) { BtnSort.IsEnabled = !running; BtnCancelSort.IsEnabled = running; SortProgress.Value = 0; }

    private async void OnVerify(object? sender, RoutedEventArgs e)
    {
        var target = Results.FirstOrDefault();
        if (target == null || string.IsNullOrEmpty(target.OutputFile)) return;

        _verifyCts?.Dispose();
        _verifyCts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<(int Percent, string Status)>(t => {
                VerifyStatus.Text = t.Status; LogBox.Text += t.Status + Environment.NewLine; LogBox.CaretIndex = int.MaxValue;
            });
            bool ok = await SortTester.VerifyAsync(target.OutputFile, prog, _verifyCts.Token);
            VerifyStatus.Text = ok ? "✓ Файл відсортовано ПРАВИЛЬНО" : "✗ Помилка сортування!";
            VerifyStatus.Foreground = ok ? Brushes.Green : Brushes.Red;
        }
        catch (Exception ex) { Log($"Помилка перевірки: {ex.Message}"); }
        finally { _verifyCts?.Dispose(); _verifyCts = null; }
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (Results.Count == 0) return;
        try
        {
            string path = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "SortResults.txt");
            await File.WriteAllLinesAsync(path, Results.Select(r => r.ToString()));
            Log($"\n💾 Результати збережено у файл: {path}");
        }
        catch (Exception ex) { Log($"Помилка збереження: {ex.Message}"); }
    }

    private void Log(string msg)
    {
        Dispatcher.UIThread.Post(() => {
            LogBox.Text += msg + Environment.NewLine;
            LogBox.CaretIndex = int.MaxValue;
        });
    }

private void DrawChart()
    {
        ChartCanvas.Children.Clear();
        if (!Results.Any()) return;

        double canvasW = ChartCanvas.Bounds.Width > 10 ? ChartCanvas.Bounds.Width : 800;
        double canvasH = 200;
        double maxTime = Results.Max(r => r.ElapsedTime.TotalMilliseconds);
        if (maxTime <= 0) maxTime = 1;

        double barW = 120; 
        double spacing = 60;
        
        double totalBlocksWidth = (Results.Count * barW) + ((Results.Count - 1) * spacing);
        
        double startX = (canvasW - totalBlocksWidth) / 2;

        var colors = new[] { Brushes.SteelBlue, Brushes.SeaGreen, Brushes.Tomato };

        for (int i = 0; i < Results.Count; i++)
        {
            var r = Results[i];
            
            double h = (r.ElapsedTime.TotalMilliseconds / maxTime) * (canvasH - 60); 
            if (h < 5) h = 5;

            double x = startX + i * (barW + spacing);

            var rect = new Rectangle { Width = barW, Height = h, Fill = colors[i % colors.Length] };
            Canvas.SetLeft(rect, x); 
            Canvas.SetBottom(rect, 40);
            ChartCanvas.Children.Add(rect);

            var lbl = new TextBlock { Text = $"{r.ElapsedTime.TotalMilliseconds:F0} мс", FontSize = 10, Width = barW, TextAlignment = TextAlignment.Center };
            Canvas.SetLeft(lbl, x); 
            Canvas.SetBottom(lbl, h + 45);
            ChartCanvas.Children.Add(lbl);

            var nlbl = new TextBlock { Text = r.MethodName, FontSize = 10, Width = barW + 40, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            Canvas.SetLeft(nlbl, x - 20); 
            Canvas.SetBottom(nlbl, 5);
            ChartCanvas.Children.Add(nlbl);
        }
    }
}
