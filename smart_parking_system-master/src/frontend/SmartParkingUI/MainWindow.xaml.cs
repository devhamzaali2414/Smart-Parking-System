// MainWindow.xaml.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SmartParkingUI
{
    public partial class MainWindow : Window
    {
        // -----------------------
        // Graph data (RL Q-values)
        // -----------------------
        private readonly List<double> _rewardHistory = new List<double>();
        private const int MAX_GRAPH_POINTS = 50;

        // Toast notifications
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer();
        private bool _toastHiding = false;

        // All images you showed in Solution Explorer
        private readonly string[] _carImages = new[]
        {
            "bicycle_blue.png",
            "bicycle_red.png",
            "bus_black.png",
            "bus_blue.png",
            "bus_yellow.png",
            "car_blue.png",
            "car_pink.png",
            "car_red.png",
            "car_white.png",
            "car_yellow.png",
            "motorbike_orange.png",
            "motorbike_red.png",
            "scooter_blue.png",
            "scooter_yellow.png"
        };

        // small nudges per-image if the artwork inside the PNG isn't centered.
        private readonly Dictionary<string, (double nudgeX, double nudgeY)> _imageNudges =
            new Dictionary<string, (double, double)>
        {
            { "car_red.png", (-2.0, 0.0) },
            { "car_blue.png", (-2.0, 0.0) },
            { "car_white.png", (-2.0, 0.0) },
            { "car_yellow.png", (0.0, 0.0) },
            { "car_pink.png", (0.0, 0.0) },
            { "bus_black.png", (-5.0, -1.0) },
            { "bus_blue.png", (-1.0, 0.0) },
            { "bus_yellow.png", (-2.0, 0.0) },
            { "bicycle_red.png", (-1.0, 0.0) },
            { "motorbike_red.png", (-1.0, 0.0) },
            { "scooter_yellow.png", (-2.0, -1.0) },
            { "motorbike_orange.png", (-1.0, 0.0) }
        };

        // shuffle pool for "random-without-replacement" selection
        private List<string> _shufflePool = new List<string>();

        // Reserved slots: slot is CLAIMED by a car that's currently driving there
        private readonly HashSet<(int r, int c)> _reservedSlots = new HashSet<(int r, int c)>();
        private readonly object _reservedLock = new object();

        // Track cells currently being traversed by moving cars (for collision avoidance)
        private readonly HashSet<(int r, int c)> _transitCells = new HashSet<(int r, int c)>();
        private readonly object _transitLock = new object();

        // Track pulsing storyboards for reserved cells
        private readonly Dictionary<(int r, int c), Storyboard> _pulsingStoryboards = new Dictionary<(int r, int c), Storyboard>();

        // Track parked overlays (badges etc.) per car visual
        private readonly Dictionary<FrameworkElement, List<FrameworkElement>> _carOverlays = new Dictionary<FrameworkElement, List<FrameworkElement>>();

        // "FULL" banner element
        private FrameworkElement _fullBanner = null;

        // Legend panel element (not placed on canvas in this version)
        private FrameworkElement _legendPanel = null;

        // Statistics
        private int _totalParked = 0;
        private int _totalRejected = 0;
        private int _carsInTransit = 0;

        private readonly HttpClient _http = new HttpClient();
        private readonly Random _rnd = new Random();

        // demo grid (0 = free, 1 = occupied/obstacle)
        private int[,] _grid =
        {
            {0,0,0,1,0,0},
            {0,1,0,1,0,0},
            {0,0,0,0,0,0},
            {1,1,0,1,0,0},
            {0,0,0,0,0,1},
            {0,0,1,0,0,0}
        };

        // Original grid to identify obstacles vs parked cars
        private readonly int[,] _originalGrid =
        {
            {0,0,0,1,0,0},
            {0,1,0,1,0,0},
            {0,0,0,0,0,0},
            {1,1,0,1,0,0},
            {0,0,0,0,0,1},
            {0,0,1,0,0,0}
        };

        // Change the default cell size to a larger value
        private double _cellSize = 140; // Increased from 110 to 140

        private readonly List<FrameworkElement> _activeCars = new List<FrameworkElement>();

        public MainWindow()
        {
            InitializeComponent();

            // Wire events in code-behind (your existing approach)
            btnLoadDataset.Click += BtnLoadDataset_Click;
            btnTrainRL.Click += BtnTrainRL_Click;
            btnStartSimulation.Click += BtnStartSimulation_Click;
            btnStep.Click += BtnStep_Click;
            btnReset.Click += BtnReset_Click;

            // Clear any leftover reserved/transit state when closing
            this.Closing += MainWindow_Closing;

            // Reward graph redraw on size changes
            GraphCanvas.SizeChanged += (s, e) => DrawRewardGraph();

            // Toast timer setup
            _toastTimer.Interval = TimeSpan.FromMilliseconds(2200);
            _toastTimer.Tick += (s, e) => HideToast();

            DrawGrid();
            DrawLegend();
            UpdateSlotCounters();

            // Initialize right panel defaults
            txtChosenSlot.Text = "N/A";
            txtDecisionSource.Text = "N/A";
            txtAstarCost.Text = "N/A";
            txtNodesExpanded.Text = "N/A";
            txtFuzzyScore.Text = "0.00";
            txtComputeTime.Text = "0.00";
            txtMlLoaded.Text = "N/A";
            txtMlUsed.Text = "N/A";
            lstTopML.Items.Clear();

            Log("UI ready. Backend url: " + txtBackendUrl.Text);
            ShowToast("UI ready. Grid always visible, details scroll on right.", new SolidColorBrush(Color.FromRgb(45, 107, 255)));
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            foreach (var kvp in _pulsingStoryboards)
            {
                try { kvp.Value.Stop(); } catch { }
            }
            _pulsingStoryboards.Clear();

            lock (_transitLock) { _transitCells.Clear(); }
            lock (_reservedLock) { _reservedSlots.Clear(); }
        }

        private void Log(string msg)
        {
            txtLogs.Text += $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
            txtLogs.ScrollToEnd();
        }

        private void ShowToast(string message, Brush background = null)
        {
            try
            {
                if (background != null)
                    ToastHost.Background = background;

                txtToast.Text = message;

                ToastHost.Visibility = Visibility.Visible;
                ToastHost.Opacity = 0;
                _toastHiding = false;

                var fadeIn = new DoubleAnimation
                {
                    From = 0,
                    To = 1,
                    Duration = TimeSpan.FromMilliseconds(180),
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                ToastHost.BeginAnimation(OpacityProperty, fadeIn);

                _toastTimer.Stop();
                _toastTimer.Start();
            }
            catch
            {
                // If toast fails, we silently ignore. Humans can’t handle UI drama.
            }
        }

        private void HideToast()
        {
            if (_toastHiding) return;
            _toastHiding = true;

            _toastTimer.Stop();

            var fadeOut = new DoubleAnimation
            {
                From = ToastHost.Opacity,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };

            fadeOut.Completed += (s, e) =>
            {
                ToastHost.Visibility = Visibility.Collapsed;
                _toastHiding = false;
            };

            ToastHost.BeginAnimation(OpacityProperty, fadeOut);
        }

        // -----------------------
        // Calculate slot statistics
        // -----------------------
        private (int free, int reserved, int parked, int obstacles, int total) GetSlotStats()
        {
            int rows = _grid.GetLength(0);
            int cols = _grid.GetLength(1);
            int total = rows * cols;
            int obstacles = 0;
            int parked = 0;
            int reserved;
            lock (_reservedLock) { reserved = _reservedSlots.Count; }

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (_originalGrid[r, c] == 1)
                        obstacles++;
                    else if (_grid[r, c] == 1)
                        parked++;
                }
            }

            int free = total - obstacles - parked - reserved;
            return (free, reserved, parked, obstacles, total);
        }

        private void UpdateSlotCounters()
        {
            var stats = GetSlotStats();

            // Update "Grid Status" panel (new)
            txtFreeCount.Text = stats.free.ToString();
            txtReservedCount.Text = stats.reserved.ToString();
            txtParkedCount.Text = stats.parked.ToString();
            txtObstacleCount.Text = stats.obstacles.ToString();

            txtCarsInTransit.Text = _carsInTransit.ToString();
            txtTotalParked.Text = _totalParked.ToString();
            txtTotalRejected.Text = _totalRejected.ToString();

            string status = $"FREE: {stats.free} | " +
                           $"IN-TRANSIT: {stats.reserved} | " +
                           $"PARKED: {stats.parked} | " +
                           $"OBSTACLES: {stats.obstacles}";

            Log($"Slots → {status}");

            if (stats.free == 0 && stats.reserved == 0)
                txtChosenSlot.Text = "LOT FULL!";
            else if (stats.free == 0)
                txtChosenSlot.Text = $"Waiting... ({stats.reserved} in transit)";
        }

        private void DrawLegend()
        {
            if (_legendPanel != null) return;

            Log("════════════════════════════════════════");
            Log("LEGEND:");
            Log("  WHITE = Free (available for new cars)");
            Log("  YELLOW/PULSING = In-Transit (car driving here - ALREADY TAKEN!)");
            Log("  GRAY = Occupied (parked) or Obstacle");
            Log("  P badge = Successfully parked");
            Log("════════════════════════════════════════");
            Log(" YELLOW slots are NOT available for new cars!");
            Log("════════════════════════════════════════");
        }

        // -----------------------
        // Draw grid cells
        // -----------------------
        private void DrawGrid()
        {
            foreach (var kvp in _pulsingStoryboards) kvp.Value.Stop();
            _pulsingStoryboards.Clear();

            if (_fullBanner != null)
            {
                ParkingCanvas.Children.Remove(_fullBanner);
                _fullBanner = null;
            }

            var toRemove = new List<UIElement>();
            foreach (UIElement ch in ParkingCanvas.Children)
            {
                if (!_activeCars.Contains(ch))
                    toRemove.Add(ch);
            }
            foreach (var r in toRemove) ParkingCanvas.Children.Remove(r);

            int rows = _grid.GetLength(0);
            int cols = _grid.GetLength(1);

            ParkingCanvas.Width = Math.Max(400, cols * _cellSize);
            ParkingCanvas.Height = Math.Max(300, rows * _cellSize);

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    Brush fill;
                    Brush stroke = new SolidColorBrush(Color.FromRgb(40, 55, 85));
                    double strokeThickness = 1.0;

                    bool isReserved;
                    lock (_reservedLock) { isReserved = _reservedSlots.Contains((r, c)); }
                    bool isOriginalObstacle = _originalGrid[r, c] == 1;

                    if (_grid[r, c] == 1)
                    {
                        fill = isOriginalObstacle ? Brushes.DarkGray : Brushes.DimGray;
                    }
                    else if (isReserved)
                    {
                        fill = new SolidColorBrush(Color.FromRgb(255, 220, 100));
                        stroke = new SolidColorBrush(Color.FromRgb(200, 150, 0));
                        strokeThickness = 2;
                    }
                    else
                    {
                        fill = Brushes.White;
                    }

                    Rectangle rect = new Rectangle
                    {
                        Width = _cellSize - 6,
                        Height = _cellSize - 6,
                        Stroke = stroke,
                        StrokeThickness = strokeThickness,
                        Fill = fill,
                        RadiusX = 6,
                        RadiusY = 6
                    };
                    Canvas.SetLeft(rect, c * _cellSize + 2);
                    Canvas.SetTop(rect, r * _cellSize + 2);

                    ParkingCanvas.Children.Insert(0, rect);

                    if (isReserved && _grid[r, c] == 0)
                    {
                        ApplyPulsingAnimation(rect, r, c);
                        AddInTransitIndicator(r, c);
                    }
                }
            }

            if (IsParkingLotFull())
                ShowFullBanner();
        }

        private void AddInTransitIndicator(int r, int c)
        {
            var indicator = new TextBlock
            {
                Text = "🚗→",
                FontSize = 16,
                Opacity = 0.6,
                IsHitTestVisible = false
            };

            var (x, y) = CellToCanvas(r, c);
            Canvas.SetLeft(indicator, x + 2);
            Canvas.SetTop(indicator, y + _cellSize - 28);

            ParkingCanvas.Children.Add(indicator);

            var moveAnim = new DoubleAnimation
            {
                From = x + 2,
                To = x + 12,
                Duration = TimeSpan.FromMilliseconds(500),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };

            indicator.BeginAnimation(Canvas.LeftProperty, moveAnim);
        }

        private bool IsParkingLotFull()
        {
            int rows = _grid.GetLength(0);
            int cols = _grid.GetLength(1);

            lock (_reservedLock)
            {
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        if (_grid[r, c] == 0 && !_reservedSlots.Contains((r, c)))
                            return false;
                    }
                }
                return true;
            }
        }

        private void ShowFullBanner()
        {
            if (_fullBanner != null) return;

            var banner = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 180, 50, 50)),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(20, 15, 20, 15),
                BorderBrush = Brushes.DarkRed,
                BorderThickness = new Thickness(3)
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            stack.Children.Add(new TextBlock
            {
                Text = "🚫",
                FontSize = 32,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            stack.Children.Add(new TextBlock
            {
                Text = "NO SLOTS AVAILABLE",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 5)
            });

            banner.Child = stack;

            Canvas.SetLeft(banner, (ParkingCanvas.Width - 240) / 2);
            Canvas.SetTop(banner, (ParkingCanvas.Height - 150) / 2);

            ParkingCanvas.Children.Add(banner);
            _fullBanner = banner;

            ShowToast("Parking lot is full.", new SolidColorBrush(Color.FromRgb(239, 68, 68)));
        }

        private void ApplyPulsingAnimation(Rectangle rect, int r, int c)
        {
            var opacityAnim = new DoubleAnimation
            {
                From = 1.0,
                To = 0.55,
                Duration = TimeSpan.FromMilliseconds(400),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };

            var storyboard = new Storyboard();
            Storyboard.SetTarget(opacityAnim, rect);
            Storyboard.SetTargetProperty(opacityAnim, new PropertyPath(UIElement.OpacityProperty));
            storyboard.Children.Add(opacityAnim);

            _pulsingStoryboards[(r, c)] = storyboard;
            storyboard.Begin(this, true);
        }

        private (double x, double y) CellToCanvas(int r, int c)
        {
            return (c * _cellSize + 4, r * _cellSize + 4);
        }

        private FrameworkElement SpawnCarImage(string imageName, int r, int c, double offsetX = 0, double offsetY = 0)
        {
            double width = _cellSize - 10;
            double height = _cellSize - 10;

            var img = new Image
            {
                Width = width,
                Height = height,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true,
                UseLayoutRounding = true,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri($"pack://application:,,,/Images/{imageName}", UriKind.Absolute);
                bmp.DecodePixelWidth = Math.Max(1, (int)width);
                bmp.DecodePixelHeight = Math.Max(1, (int)height);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();

                img.Source = bmp;
            }
            catch (Exception ex)
            {
                Log("Image load error: " + ex.Message);
                ShowToast("Image load error. Check /Images in project.", new SolidColorBrush(Color.FromRgb(245, 158, 11)));
            }

            var (x, y) = CellToCanvas(r, c);

            if (_imageNudges.TryGetValue(imageName, out var nudge))
            {
                offsetX += nudge.nudgeX;
                offsetY += nudge.nudgeY;
            }

            double left = Math.Round(x + (_cellSize - width) / 2 + offsetX);
            double top = Math.Round(y + (_cellSize - height) / 2 + offsetY);

            Canvas.SetLeft(img, left);
            Canvas.SetTop(img, top);

            ParkingCanvas.Children.Add(img);
            _activeCars.Add(img);
            _carOverlays[img] = new List<FrameworkElement>();

            return img;
        }

        private bool TryAcquireCell(int r, int c)
        {
            lock (_transitLock)
            {
                if (_transitCells.Contains((r, c)))
                    return false;
                _transitCells.Add((r, c));
                return true;
            }
        }

        private void ReleaseCell(int r, int c)
        {
            lock (_transitLock)
            {
                _transitCells.Remove((r, c));
            }
        }

        private Task AnimateSingleStepAsync(FrameworkElement car, (int r, int c) from, (int r, int c) to, double durationSeconds)
        {
            var tcs = new TaskCompletionSource<bool>();

            double elementWidth = double.IsNaN(car.Width) || car.Width <= 0 ? _cellSize - 12 : car.Width;
            double elementHeight = double.IsNaN(car.Height) || car.Height <= 0 ? _cellSize - 18 : car.Height;

            var (sx, sy) = CellToCanvas(from.r, from.c);
            var (ex, ey) = CellToCanvas(to.r, to.c);

            double fromLeft = Math.Round(sx + (_cellSize - elementWidth) / 2);
            double toLeft = Math.Round(ex + (_cellSize - elementWidth) / 2);
            double fromTop = Math.Round(sy + (_cellSize - elementHeight) / 2);
            double toTop = Math.Round(ey + (_cellSize - elementHeight) / 2);

            var storyboard = new Storyboard { FillBehavior = FillBehavior.Stop };

            var animX = new DoubleAnimation
            {
                From = fromLeft,
                To = toLeft,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(animX, car);
            Storyboard.SetTargetProperty(animX, new PropertyPath("(Canvas.Left)"));

            var animY = new DoubleAnimation
            {
                From = fromTop,
                To = toTop,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(animY, car);
            Storyboard.SetTargetProperty(animY, new PropertyPath("(Canvas.Top)"));

            storyboard.Children.Add(animX);
            storyboard.Children.Add(animY);

            storyboard.Completed += (s, e) =>
            {
                Canvas.SetLeft(car, toLeft);
                Canvas.SetTop(car, toTop);
                tcs.SetResult(true);
            };

            storyboard.Begin(this, true);
            return tcs.Task;
        }

        private async Task AnimateCarAlongPathWithCollisionAsync(FrameworkElement car, List<(int r, int c)> path, double stepDurationSeconds = 0.25)
        {
            if (path == null || path.Count < 2) return;

            ParkingCanvas.Width = 6 * _cellSize;
            ParkingCanvas.Height = 6 * _cellSize;
            var startCell = path[0];

            while (!TryAcquireCell(startCell.r, startCell.c))
                await Task.Delay(30 + _rnd.Next(50));

            try
            {
                for (int i = 0; i < path.Count - 1; i++)
                {
                    var from = path[i];
                    var to = path[i + 1];

                    while (!TryAcquireCell(to.r, to.c))
                        await Task.Delay(40 + _rnd.Next(60));

                    await AnimateSingleStepAsync(car, from, to, stepDurationSeconds);
                    ReleaseCell(from.r, from.c);
                }
            }
            finally
            {
                var lastCell = path[path.Count - 1];
                ReleaseCell(lastCell.r, lastCell.c);
            }
        }

        private FrameworkElement CreateParkingBadge()
        {
            var grid = new Grid { Width = 20, Height = 20 };

            var circle = new Ellipse
            {
                Width = 20,
                Height = 20,
                Fill = new SolidColorBrush(Color.FromRgb(30, 100, 200)),
                Stroke = Brushes.White,
                StrokeThickness = 1.5
            };

            var text = new TextBlock
            {
                Text = "P",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            };

            grid.Children.Add(circle);
            grid.Children.Add(text);
            return grid;
        }

        private void ApplyParkedEffect(FrameworkElement car, int destRow, int destCol)
        {
            var scaleTransform = new ScaleTransform(1.0, 1.0);
            car.RenderTransform = scaleTransform;

            var badge = CreateParkingBadge();
            var (cellX, cellY) = CellToCanvas(destRow, destCol);

            Canvas.SetLeft(badge, cellX + _cellSize - 24);
            Canvas.SetTop(badge, cellY + 2);

            ParkingCanvas.Children.Add(badge);
            _activeCars.Add(badge);

            if (_carOverlays.ContainsKey(car))
                _carOverlays[car].Add(badge);
        }

        private async Task SpawnCarImageAndDriveAsync(List<(int r, int c)> path, string imageName, double durationSeconds = 1.2, double offsetX = 0.0, double offsetY = 0.0)
        {
            if (path == null || path.Count == 0) return;
            var start = path[0];
            var dest = path[path.Count - 1];

            _carsInTransit++;
            UpdateSlotCounters();
            Log($" Car spawned, driving to ({dest.r},{dest.c})... [{_carsInTransit} in transit]");

            var car = SpawnCarImage(imageName, start.r, start.c, offsetX, offsetY);

            double stepDuration = Math.Max(0.15, durationSeconds / Math.Max(1, path.Count - 1));
            await AnimateCarAlongPathWithCollisionAsync(car, path, stepDuration);

            _carsInTransit--;
            UpdateSlotCounters();
            ApplyParkedEffect(car, dest.r, dest.c);
        }

        private void DrawPath(JsonElement pathEl)
        {
            foreach (var el in pathEl.EnumerateArray())
            {
                int r = el[0].GetInt32();
                int c = el[1].GetInt32();

                Rectangle rect = new Rectangle
                {
                    Width = _cellSize - 8,
                    Height = _cellSize - 8,
                    Fill = new SolidColorBrush(Color.FromArgb(100, 255, 100, 50)),
                    Stroke = Brushes.OrangeRed,
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 2, 2 },
                    RadiusX = 6,
                    RadiusY = 6
                };
                Canvas.SetLeft(rect, c * _cellSize + 4);
                Canvas.SetTop(rect, r * _cellSize + 4);
                ParkingCanvas.Children.Insert(0, rect);
            }
        }

        private int[][] GetAvailableSlotsFromGrid()
        {
            var slots = new List<int[]>();
            int rows = _grid.GetLength(0);
            int cols = _grid.GetLength(1);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    lock (_reservedLock)
                    {
                        if (_grid[r, c] == 0 && !_reservedSlots.Contains((r, c)))
                            slots.Add(new int[] { r, c });
                    }
                }
            }
            return slots.ToArray();
        }

        // -----------------------
        // UI Handlers
        // -----------------------
        private async void BtnStartSimulation_Click(object sender, RoutedEventArgs e)
        {
            Log("━━━━━━ START SIMULATION ━━━━━━");

            if (IsParkingLotFull())
            {
                ShowToast("Parking lot is full. No slots available.", new SolidColorBrush(Color.FromRgb(239, 68, 68)));
                MessageBox.Show("Parking lot is full!\nNo slots available.", "Parking Full", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var tasks = new List<Task>();
            for (int i = 0; i < 3; i++)
            {
                if (IsParkingLotFull()) break;

                tasks.Add(CallSimulateArrivalAndRenderAsync());
                await Task.Delay(400);
            }

            await Task.WhenAll(tasks);
            Log("━━━━━━ SIMULATION COMPLETE ━━━━━━");
            ShowToast("Simulation complete.", new SolidColorBrush(Color.FromRgb(22, 199, 132)));
        }

        private async void BtnStep_Click(object sender, RoutedEventArgs e)
        {
            if (IsParkingLotFull())
            {
                ShowToast("No slots. Wait for in-transit cars to park.", new SolidColorBrush(Color.FromRgb(245, 158, 11)));
                MessageBox.Show("No slots available.\nWait for in-transit cars to park.", "No Slots", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await CallSimulateArrivalAndRenderAsync();
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            Log("━━━━━━ RESET ━━━━━━");

            foreach (var kvp in _pulsingStoryboards)
            {
                try { kvp.Value.Stop(); } catch { }
            }
            _pulsingStoryboards.Clear();

            foreach (var kvp in _carOverlays)
            {
                foreach (var overlay in kvp.Value)
                {
                    try
                    {
                        ParkingCanvas.Children.Remove(overlay);
                        _activeCars.Remove(overlay);
                    }
                    catch { }
                }
            }
            _carOverlays.Clear();

            foreach (var car in _activeCars.ToList())
            {
                try { ParkingCanvas.Children.Remove(car); } catch { }
            }
            _activeCars.Clear();

            lock (_transitLock) { _transitCells.Clear(); }
            lock (_reservedLock) { _reservedSlots.Clear(); }

            _totalParked = 0;
            _totalRejected = 0;
            _carsInTransit = 0;

            _rewardHistory.Clear();
            DrawRewardGraph();

            _grid = new int[,]
            {
                {0,0,0,1,0,0},
                {0,1,0,1,0,0},
                {0,0,0,0,0,0},
                {1,1,0,1,0,0},
                {0,0,0,0,0,1},
                {0,0,1,0,0,0}
            };

            DrawGrid();

            txtChosenSlot.Text = "N/A";
            txtDecisionSource.Text = "N/A";
            txtAstarCost.Text = "N/A";
            txtNodesExpanded.Text = "N/A";

            pbFuzzyLow.Value = pbFuzzyMed.Value = pbFuzzyHigh.Value = 0;
            lblFuzzyLow.Text = lblFuzzyMed.Text = lblFuzzyHigh.Text = "0.00";
            txtFuzzyScore.Text = "0.00";

            lstTopQ.Items.Clear();

            txtMlLoaded.Text = "N/A";
            txtMlUsed.Text = "N/A";
            lstTopML.Items.Clear();

            txtComputeTime.Text = "0.00";

            UpdateSlotCounters();
            Log("Reset complete");
            ShowToast("Reset complete.", new SolidColorBrush(Color.FromRgb(45, 107, 255)));
        }

        private async void BtnLoadDataset_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                btnLoadDataset.IsEnabled = false;
                Log("Loading dataset...");
                ShowToast("Loading dataset...", new SolidColorBrush(Color.FromRgb(45, 107, 255)));

                string baseUrl = txtBackendUrl.Text.Trim().TrimEnd('/');
                string url = baseUrl + "/load_dataset";

                var payload = new { timestamp = DateTime.UtcNow.ToString("s") };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var resp = await _http.PostAsync(url, content, cts.Token);

                var respText = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"Load dataset failed: {resp.StatusCode} {respText}");

                Log($"Load dataset done. Server: {respText}");
                ShowToast("Dataset loaded successfully.", new SolidColorBrush(Color.FromRgb(22, 199, 132)));
                MessageBox.Show("Dataset loaded successfully.", "Done", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Load dataset error: " + ex.Message);
                ShowToast("Load dataset failed. Check backend URL.", new SolidColorBrush(Color.FromRgb(239, 68, 68)));
                MessageBox.Show(ex.Message, "Load Dataset", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnLoadDataset.IsEnabled = true;
            }
        }

        private async void BtnTrainRL_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                btnTrainRL.IsEnabled = false;
                Log("Start RL training (requesting backend)...");
                ShowToast("Starting RL training...", new SolidColorBrush(Color.FromRgb(45, 107, 255)));

                string baseUrl = txtBackendUrl.Text.Trim().TrimEnd('/');
                string url = baseUrl + "/train";

                var payload = new { episodes = 1000, timestamp = DateTime.UtcNow.ToString("s") };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");

                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                var resp = await _http.PostAsync(url, content, cts.Token);

                var respText = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"Train RL failed: {resp.StatusCode} {respText}");

                Log($"Training finished (backend): {respText}");
                ShowToast("RL training completed (backend).", new SolidColorBrush(Color.FromRgb(22, 199, 132)));
                MessageBox.Show("Training started/completed on backend. See logs for details.", "Training", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log("Training error: " + ex.Message);
                ShowToast("RL training failed. Check backend logs.", new SolidColorBrush(Color.FromRgb(239, 68, 68)));
                MessageBox.Show(ex.Message, "Train RL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnTrainRL.IsEnabled = true;
            }
        }

        private void EnsureShufflePool()
        {
            if (_shufflePool == null || _shufflePool.Count == 0)
            {
                _shufflePool = new List<string>(_carImages);
                for (int i = _shufflePool.Count - 1; i > 0; i--)
                {
                    int j = _rnd.Next(i + 1);
                    (_shufflePool[i], _shufflePool[j]) = (_shufflePool[j], _shufflePool[i]);
                }
            }
        }

        private string PickVehicleFromPool()
        {
            EnsureShufflePool();
            int idx = _rnd.Next(_shufflePool.Count);
            string pick = _shufflePool[idx];
            _shufflePool.RemoveAt(idx);
            return pick;
        }

        // -----------------------
        // Core: Simulate arrival
        // -----------------------
        private async Task CallSimulateArrivalAndRenderAsync()
        {
            try
            {
                if (IsParkingLotFull())
                {
                    _totalRejected++;
                    UpdateSlotCounters();
                    txtChosenSlot.Text = "NO SLOTS";
                    DrawGrid();
                    ShowToast("Rejected: No slots available.", new SolidColorBrush(Color.FromRgb(245, 158, 11)));
                    return;
                }

                int rows = _grid.GetLength(0);
                int cols = _grid.GetLength(1);

                int[][] gridPayload = new int[rows][];
                for (int r = 0; r < rows; r++)
                {
                    gridPayload[r] = new int[cols];
                    for (int c = 0; c < cols; c++) gridPayload[r][c] = _grid[r, c];
                }

                int entrySide = _rnd.Next(4);
                int[] entry = entrySide switch
                {
                    0 => new int[] { 0, _rnd.Next(cols) },
                    1 => new int[] { _rnd.Next(rows), cols - 1 },
                    2 => new int[] { rows - 1, _rnd.Next(cols) },
                    _ => new int[] { _rnd.Next(rows), 0 }
                };

                var availableSlots = GetAvailableSlotsFromGrid();
                Log($"Requesting slot... ({availableSlots.Length} slots available to backend)");

                var payload = new
                {
                    grid = gridPayload,
                    entry = entry,
                    timestamp = DateTime.UtcNow.ToString("s"),
                    available_slots = availableSlots,
                    state_features = new { }
                };

                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                string url = txtBackendUrl.Text.Trim().TrimEnd('/') + "/simulate/arrival";

                var resp = await _http.PostAsync(url, content);
                string respJson = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"Server error: {resp.StatusCode} {respJson}");

                using var doc = JsonDocument.Parse(respJson);
                var root = doc.RootElement;

                List<(int r, int c)> pathList = null;
                int chosenR = -1, chosenC = -1;

                if (root.TryGetProperty("chosen_slot", out JsonElement chosenEl))
                {
                    chosenR = chosenEl[0].GetInt32();
                    chosenC = chosenEl[1].GetInt32();

                    if (chosenR == -1 || chosenC == -1)
                    {
                        txtChosenSlot.Text = "NONE (-1,-1)";
                        _totalRejected++;
                        UpdateSlotCounters();
                        DrawGrid();
                        ShowToast("Rejected by backend (-1,-1).", new SolidColorBrush(Color.FromRgb(245, 158, 11)));
                        return;
                    }

                    txtChosenSlot.Text = $"({chosenR}, {chosenC})";

                    lock (_reservedLock) { _reservedSlots.Add((chosenR, chosenC)); }
                    DrawGrid();
                    UpdateSlotCounters();
                }

                if (root.TryGetProperty("path", out JsonElement pathEl))
                {
                    DrawGrid();
                    DrawPath(pathEl);
                    pathList = new List<(int r, int c)>();
                    foreach (var el in pathEl.EnumerateArray())
                        pathList.Add((el[0].GetInt32(), el[1].GetInt32()));
                }
                else
                {
                    DrawGrid();
                }

                // -----------------------
                // Explainability
                // -----------------------
                if (root.TryGetProperty("explainability", out JsonElement expl))
                {
                    if (expl.TryGetProperty("final_decision", out var fd))
                        txtDecisionSource.Text = fd.GetString() ?? "N/A";
                    else
                        txtDecisionSource.Text = "N/A";

                    if (expl.TryGetProperty("a_star", out JsonElement astarEl))
                    {
                        if (astarEl.TryGetProperty("path_length", out JsonElement pl))
                            txtAstarCost.Text = pl.GetInt32().ToString();
                        else
                            txtAstarCost.Text = "N/A";

                        if (astarEl.TryGetProperty("nodes_expanded", out JsonElement ne))
                            txtNodesExpanded.Text = ne.GetInt32().ToString();
                        else
                            txtNodesExpanded.Text = "N/A";
                    }

                    if (expl.TryGetProperty("fuzzy", out JsonElement fuzzyEl))
                    {
                        if (fuzzyEl.TryGetProperty("members", out JsonElement members))
                        {
                            double low = members.TryGetProperty("low", out var lowEl) ? lowEl.GetDouble() : 0;
                            double med = members.TryGetProperty("med", out var medEl) ? medEl.GetDouble() : 0;
                            double high = members.TryGetProperty("high", out var highEl) ? highEl.GetDouble() : 0;

                            pbFuzzyLow.Value = low;
                            pbFuzzyMed.Value = med;
                            pbFuzzyHigh.Value = high;

                            lblFuzzyLow.Text = low.ToString("0.00");
                            lblFuzzyMed.Text = med.ToString("0.00");
                            lblFuzzyHigh.Text = high.ToString("0.00");
                        }

                        if (fuzzyEl.TryGetProperty("score", out var sc))
                            txtFuzzyScore.Text = sc.GetDouble().ToString("0.00");
                        else
                            txtFuzzyScore.Text = "0.00";
                    }

                    if (expl.TryGetProperty("rl", out JsonElement rlEl) && rlEl.TryGetProperty("top_actions", out JsonElement topArr))
                    {
                        lstTopQ.Items.Clear();
                        foreach (var a in topArr.EnumerateArray())
                        {
                            var slot = a.GetProperty("slot");
                            double qv = a.GetProperty("q").GetDouble();
                            lstTopQ.Items.Add($"({slot[0].GetInt32()},{slot[1].GetInt32()}) → Q={qv:0.00}");
                        }
                    }

                    lstTopML.Items.Clear();
                    if (expl.TryGetProperty("ml", out var mlEl))
                    {
                        if (mlEl.TryGetProperty("model_loaded", out var mlLoaded))
                            txtMlLoaded.Text = mlLoaded.ValueKind == JsonValueKind.True ? "Yes" :
                                               mlLoaded.ValueKind == JsonValueKind.False ? "No" : "N/A";
                        else
                            txtMlLoaded.Text = "N/A";

                        if (mlEl.TryGetProperty("status", out var mlStatus))
                        {
                            var status = mlStatus.GetString() ?? "N/A";
                            txtMlUsed.Text = string.Equals(status, "used", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No";
                        }
                        else
                        {
                            txtMlUsed.Text = "N/A";
                        }

                        if (mlEl.TryGetProperty("top_slots", out var mlSlots) && mlSlots.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var t in mlSlots.EnumerateArray().Take(3))
                            {
                                var slot = t.GetProperty("slot");
                                double p = t.TryGetProperty("p_good", out var pEl) ? pEl.GetDouble() : 0.0;
                                lstTopML.Items.Add($"({slot[0].GetInt32()},{slot[1].GetInt32()}) → p={p:0.00}");
                            }
                        }
                    }

                    if (expl.TryGetProperty("why", out JsonElement whyArr) && whyArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in whyArr.EnumerateArray())
                        {
                            if (item.TryGetProperty("source", out var src) && src.GetString() == "RL")
                            {
                                if (item.TryGetProperty("detail", out var detail) &&
                                    detail.TryGetProperty("top_actions", out var topActions) &&
                                    topActions.ValueKind == JsonValueKind.Array &&
                                    topActions.GetArrayLength() > 0)
                                {
                                    double qValue = topActions[0].GetProperty("q").GetDouble();

                                    _rewardHistory.Add(qValue);
                                    if (_rewardHistory.Count > MAX_GRAPH_POINTS)
                                        _rewardHistory.RemoveAt(0);

                                    DrawRewardGraph();
                                }
                            }
                        }
                    }
                }

                if (root.TryGetProperty("metrics", out JsonElement metricsEl) &&
                    metricsEl.TryGetProperty("compute_time_ms", out JsonElement ct))
                {
                    double ms = ct.GetDouble();
                    txtComputeTime.Text = ms.ToString("0.00");
                }
                else
                {
                    txtComputeTime.Text = "0.00";
                }

                // Spawn & animate car
                if (pathList != null && pathList.Count > 0 && chosenR >= 0 && chosenC >= 0)
                {
                    string pick = PickVehicleFromPool();
                    double additionalOffset = (_activeCars.Count % 3) * 2.0 - 2.0;

                    int finalR = chosenR;
                    int finalC = chosenC;

                    UpdateSlotCounters();

                    var animTask = SpawnCarImageAndDriveAsync(
                        pathList,
                        pick,
                        durationSeconds: 1.5 + _rnd.NextDouble() * 0.5,
                        offsetX: additionalOffset,
                        offsetY: 0
                    );

                    _ = animTask.ContinueWith(t =>
                    {
                        Dispatcher.Invoke(() =>
                        {
                            try
                            {
                                if (_pulsingStoryboards.TryGetValue((finalR, finalC), out var sb))
                                {
                                    try { sb.Stop(); } catch { }
                                    _pulsingStoryboards.Remove((finalR, finalC));
                                }

                                lock (_reservedLock) { _reservedSlots.Remove((finalR, finalC)); }
                                _grid[finalR, finalC] = 1;
                                _totalParked++;

                                DrawGrid();
                                Log($"✓ Car PARKED at ({finalR},{finalC}) - Total: {_totalParked}");
                                UpdateSlotCounters();
                                ShowToast($"Parked at ({finalR},{finalC}).", new SolidColorBrush(Color.FromRgb(22, 199, 132)));
                            }
                            catch (Exception ex)
                            {
                                Log("Post-animation error: " + ex.Message);
                                ShowToast("Post-animation error. Check logs.", new SolidColorBrush(Color.FromRgb(239, 68, 68)));
                            }
                        });
                    }, TaskScheduler.Default);
                }
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
                ShowToast("Error: " + ex.Message, new SolidColorBrush(Color.FromRgb(239, 68, 68)));
                MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // -----------------------
        // Graph drawing method
        // -----------------------
        private void DrawRewardGraph()
        {
            GraphCanvas.Children.Clear();

            if (_rewardHistory == null || _rewardHistory.Count < 2)
                return;

            double w = GraphCanvas.ActualWidth;
            double h = GraphCanvas.ActualHeight;

            if (w <= 1 || h <= 1)
            {
                w = GraphCanvas.Width > 0 ? GraphCanvas.Width : 360;
                h = GraphCanvas.Height > 0 ? GraphCanvas.Height : 150;
            }

            // Padding around plot area
            double padL = 40;
            double padR = 14;
            double padT = 14;
            double padB = 28;

            double plotW = Math.Max(1, w - padL - padR);
            double plotH = Math.Max(1, h - padT - padB);

            // -----------------------------
            // 1) Take last MAX_GRAPH_POINTS
            // -----------------------------
            int rawCount = Math.Min(MAX_GRAPH_POINTS, _rewardHistory.Count);
            var raw = _rewardHistory.Skip(_rewardHistory.Count - rawCount).ToList();

            // ----------------------------------------------------------
            // 2) Downsample to fit width (prevents "congested spaghetti")
            //    Rule: at most ~1 point per 10px (tweak if you want)
            // ----------------------------------------------------------
            int maxPointsByWidth = Math.Max(12, (int)(plotW / 10.0));
            int targetCount = Math.Min(rawCount, maxPointsByWidth);

            List<double> data;
            if (targetCount >= rawCount)
            {
                data = raw;
            }
            else
            {
                data = new List<double>(targetCount);
                for (int i = 0; i < targetCount; i++)
                {
                    // sample evenly from raw
                    double t = i / (double)(targetCount - 1);
                    int idx = (int)Math.Round(t * (rawCount - 1));
                    data.Add(raw[idx]);
                }
            }

            int n = data.Count;

            double minV = data.Min();
            double maxV = data.Max();

            if (Math.Abs(maxV - minV) < 1e-9)
            {
                maxV += 1;
                minV -= 1;
            }

            double range = maxV - minV;
            maxV += range * 0.08;
            minV -= range * 0.08;

            double MapX(int i)
            {
                if (n == 1) return padL;
                return padL + (i / (double)(n - 1)) * plotW;
            }

            double MapY(double v)
            {
                return padT + (maxV - v) / (maxV - minV) * plotH;
            }

            // ---- background grid ----
            int gridLines = 4;
            for (int i = 0; i <= gridLines; i++)
            {
                double y = padT + (i / (double)gridLines) * plotH;

                var gl = new Line
                {
                    X1 = padL,
                    X2 = padL + plotW,
                    Y1 = y,
                    Y2 = y,
                    Stroke = new SolidColorBrush(Color.FromRgb(210, 220, 240)),
                    StrokeThickness = 1,
                    Opacity = 0.55,
                    IsHitTestVisible = false
                };
                GraphCanvas.Children.Add(gl);

                double val = maxV - (i / (double)gridLines) * (maxV - minV);
                var label = new TextBlock
                {
                    Text = val.ToString("0.00"),
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(90, 110, 140)),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(label, 2);
                Canvas.SetTop(label, y - 8);
                GraphCanvas.Children.Add(label);
            }

            // ---- axes ----
            var axisColor = new SolidColorBrush(Color.FromRgb(120, 140, 170));

            GraphCanvas.Children.Add(new Line
            {
                X1 = padL,
                X2 = padL,
                Y1 = padT,
                Y2 = padT + plotH,
                Stroke = axisColor,
                StrokeThickness = 1.2,
                Opacity = 0.9,
                IsHitTestVisible = false
            });

            GraphCanvas.Children.Add(new Line
            {
                X1 = padL,
                X2 = padL + plotW,
                Y1 = padT + plotH,
                Y2 = padT + plotH,
                Stroke = axisColor,
                StrokeThickness = 1.2,
                Opacity = 0.9,
                IsHitTestVisible = false
            });

            // ---- polyline ----
            var line = new Polyline
            {
                Stroke = Brushes.LimeGreen,
                StrokeThickness = 2.2,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };

            for (int i = 0; i < n; i++)
                line.Points.Add(new Point(MapX(i), MapY(data[i])));

            GraphCanvas.Children.Add(line);

            // ----------------------------------------------------------
            // 3) Draw fewer dots (only every k points)
            // ----------------------------------------------------------
            int dotEvery = Math.Max(1, n / 12);   // about 12 dots max
            double dotR = 2.4;

            for (int i = 0; i < n; i += dotEvery)
            {
                var dot = new Ellipse
                {
                    Width = dotR * 2,
                    Height = dotR * 2,
                    Fill = Brushes.LimeGreen,
                    Stroke = Brushes.White,
                    StrokeThickness = 1,
                    IsHitTestVisible = false
                };

                Canvas.SetLeft(dot, MapX(i) - dotR);
                Canvas.SetTop(dot, MapY(data[i]) - dotR);
                GraphCanvas.Children.Add(dot);
            }

            // ---- last value label ----
            double lastV = data[n - 1];
            var lastLabel = new TextBlock
            {
                Text = $"Last: {lastV:0.00}",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(70, 90, 120)),
                Background = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                Padding = new Thickness(4, 2, 4, 2),
                IsHitTestVisible = false
            };

            double lx = Math.Min(padL + plotW - 70, MapX(n - 1) + 6);
            double ly = Math.Max(padT, MapY(lastV) - 14);

            Canvas.SetLeft(lastLabel, lx);
            Canvas.SetTop(lastLabel, ly);
            GraphCanvas.Children.Add(lastLabel);
        }

    }
}
