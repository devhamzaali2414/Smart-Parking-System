using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using SmartParkingUI.Models;
using SmartParkingUI.Services;

namespace SmartParkingUI.ViewModels
{
    public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly BackendApiClient _api = new BackendApiClient();
        private readonly Random _rnd = new Random();
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private bool _disposed;

        public event PropertyChangedEventHandler? PropertyChanged;

        // Notify MainWindow to animate/draw based on response
        public event Action<SimulateArrivalResponse, int[], int[][]>? SimulationResult;

        // Bindables (Right panel)
        private string _backendUrl = "http://127.0.0.1:8000";
        public string BackendUrl { get => _backendUrl; set { _backendUrl = value; OnPropertyChanged(); } }

        private string _chosenSlot = "N/A";
        public string ChosenSlot { get => _chosenSlot; set { _chosenSlot = value; OnPropertyChanged(); } }

        private string _decisionSource = "N/A";
        public string DecisionSource { get => _decisionSource; set { _decisionSource = value; OnPropertyChanged(); } }

        private string _astarCost = "N/A";
        public string AStarCost { get => _astarCost; set { _astarCost = value; OnPropertyChanged(); } }

        private string _nodesExpanded = "N/A";
        public string NodesExpanded { get => _nodesExpanded; set { _nodesExpanded = value; OnPropertyChanged(); } }

        private double _fuzzyLow;
        public double FuzzyLow { get => _fuzzyLow; set { _fuzzyLow = value; OnPropertyChanged(); } }

        private double _fuzzyMed;
        public double FuzzyMed { get => _fuzzyMed; set { _fuzzyMed = value; OnPropertyChanged(); } }

        private double _fuzzyHigh;
        public double FuzzyHigh { get => _fuzzyHigh; set { _fuzzyHigh = value; OnPropertyChanged(); } }

        private string _fuzzyScore = "0.00";
        public string FuzzyScore { get => _fuzzyScore; set { _fuzzyScore = value; OnPropertyChanged(); } }

        private string _mlLoaded = "N/A";
        public string MlLoaded { get => _mlLoaded; set { _mlLoaded = value; OnPropertyChanged(); } }

        private string _mlUsed = "N/A";
        public string MlUsed { get => _mlUsed; set { _mlUsed = value; OnPropertyChanged(); } }

        private string _computeTime = "0.00";
        public string ComputeTime { get => _computeTime; set { _computeTime = value; OnPropertyChanged(); } }

        public ObservableCollection<string> Logs { get; } = new();
        public ObservableCollection<string> TopQ { get; } = new();
        public ObservableCollection<string> TopML { get; } = new();

        // Commands
        public ICommand LoadDatasetCommand { get; }
        public ICommand TrainRlCommand { get; }
        public ICommand StepCommand { get; }
        public ICommand ResetCommand { get; }

        // Grid is owned by MainWindow, but VM needs sizes to create arrivals
        public int Rows { get; set; } = 6;
        public int Cols { get; set; } = 6;

        public MainViewModel(string? backendUrl = null)
        {
            if (!string.IsNullOrWhiteSpace(backendUrl))
                BackendUrl = backendUrl.Trim();

            LoadDatasetCommand = new AsyncCommand(LoadDatasetAsync);
            TrainRlCommand = new AsyncCommand(TrainRlAsync);
            StepCommand = new AsyncCommand(StepAsync);
            ResetCommand = new AsyncCommand(async () => { ResetPanels(); await Task.CompletedTask; });

            Log($"UI ready. Backend: {BackendUrl}");
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private void Log(string msg)
        {
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                Logs.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
                while (Logs.Count > 400) Logs.RemoveAt(0);
            }));
        }

        private int[] RandomEntry()
        {
            int side = _rnd.Next(4);
            return side switch
            {
                0 => new[] { 0, _rnd.Next(Cols) },
                1 => new[] { _rnd.Next(Rows), Cols - 1 },
                2 => new[] { Rows - 1, _rnd.Next(Cols) },
                _ => new[] { _rnd.Next(Rows), 0 }
            };
        }

        public async Task LoadDatasetAsync()
        {
            ThrowIfDisposed();
            try
            {
                Log("Loading dataset...");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                await _api.LoadDatasetAsync(BackendUrl, cts.Token);
                Log("Dataset loaded.");
            }
            catch (Exception ex)
            {
                Log("Load dataset error: " + ex.Message);
                MessageBox.Show(ex.Message, "Load Dataset", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task TrainRlAsync()
        {
            ThrowIfDisposed();
            try
            {
                Log("Training RL on backend...");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                cts.CancelAfter(TimeSpan.FromMinutes(10));
                await _api.TrainRlAsync(BackendUrl, 1000, cts.Token);
                Log("RL training done.");
            }
            catch (Exception ex)
            {
                Log("Train error: " + ex.Message);
                MessageBox.Show(ex.Message, "Train RL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // MainWindow passes current grid + available slots computed there
        public async Task StepAsync()
        {
            ThrowIfDisposed();
            try
            {
                var entry = RandomEntry();

                // MainWindow will supply these via SimulationResult call inputs (it owns the grid)
                // We trigger SimulationResult from MainWindow by calling VM.RequestStep(grid, slots)
                Log("Step pressed (waiting for MainWindow to provide grid/slots)...");
            }
            catch (Exception ex)
            {
                Log("Step error: " + ex.Message);
            }
        }

        // MainWindow calls this with current grid + available slots (excluding reserved)
        public async Task RequestStepAsync(int[][] grid, int[] entry, int[][] availableSlots)
        {
            ThrowIfDisposed();
            try
            {
                var req = new
                {
                    grid,
                    entry,
                    timestamp = DateTime.UtcNow.ToString("s"),
                    available_slots = availableSlots,
                    state_features = new { }
                };

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(30));

                var resp = await _api.SimulateArrivalAsync(BackendUrl, req, cts.Token);

                ApplyExplainability(resp);

                SimulationResult?.Invoke(resp, entry, availableSlots);
            }
            catch (Exception ex)
            {
                Log("Simulate error: " + ex.Message);
                MessageBox.Show(ex.Message, "Simulate", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ApplyExplainability(SimulateArrivalResponse resp)
        {
            var cs = resp.ChosenSlot ?? new[] { -1, -1 };
            ChosenSlot = cs[0] < 0 ? "N/A" : $"({cs[0]}, {cs[1]})";

            DecisionSource = resp.Explainability?.FinalDecision ?? "N/A";

            AStarCost = resp.Explainability?.AStar?.PathLength?.ToString() ?? "N/A";
            NodesExpanded = resp.Explainability?.AStar?.NodesExpanded?.ToString() ?? "N/A";

            var members = resp.Explainability?.Fuzzy?.Members ?? new Dictionary<string, double>();
            members.TryGetValue("low", out var low);
            members.TryGetValue("med", out var med);
            members.TryGetValue("high", out var high);

            FuzzyLow = low;
            FuzzyMed = med;
            FuzzyHigh = high;

            FuzzyScore = (resp.Explainability?.Fuzzy?.Score ?? 0.0).ToString("0.00");

            TopQ.Clear();
            foreach (var a in (resp.Explainability?.Rl?.TopActions ?? new List<RlAction>()).Take(3))
                TopQ.Add($"({a.Slot[0]},{a.Slot[1]}) → Q={a.Q:0.00}");

            var ml = resp.Explainability?.Ml;
            MlLoaded = ml == null ? "N/A" : (ml.ModelLoaded ? "Yes" : "No");
            MlUsed = ml == null ? "N/A" : (string.Equals(ml.Status, "used", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No");

            TopML.Clear();
            foreach (var t in (ml?.TopSlots ?? new List<MlSlot>()).Take(3))
                TopML.Add($"({t.Slot[0]},{t.Slot[1]}) → p={t.PGood:0.00}");

            if (resp.Metrics != null && resp.Metrics.TryGetValue("compute_time_ms", out var v))
            {
                if (double.TryParse(v?.ToString(), out var ms))
                    ComputeTime = ms.ToString("0.00");
            }

            Log($"Decision={DecisionSource}, Slot={ChosenSlot}, A*Len={AStarCost}, Time={ComputeTime}ms");
        }

        public void ResetPanels()
        {
            ChosenSlot = "N/A";
            DecisionSource = "N/A";
            AStarCost = "N/A";
            NodesExpanded = "N/A";
            FuzzyLow = FuzzyMed = FuzzyHigh = 0;
            FuzzyScore = "0.00";
            MlLoaded = "N/A";
            MlUsed = "N/A";
            ComputeTime = "0.00";
            TopQ.Clear();
            TopML.Clear();
            Log("Panels reset.");
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(MainViewModel));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _lifetimeCts.Cancel(); } catch { }
            try { _lifetimeCts.Dispose(); } catch { }
            try { _api.Dispose(); } catch { }
        }
    }

    public sealed class AsyncCommand : ICommand
    {
        private readonly Func<Task> _execute;
        private bool _isExecuting;

        public AsyncCommand(Func<Task> execute) => _execute = execute;

        public bool CanExecute(object? parameter) => !_isExecuting;
        public event EventHandler? CanExecuteChanged;

        public async void Execute(object? parameter)
        {
            if (_isExecuting) return;
            _isExecuting = true;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            try { await _execute(); }
            finally
            {
                _isExecuting = false;
                CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
