using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;
using WpfPath = System.Windows.Shapes.Path;

namespace GeminiQuotaMonitor {
    public class Program {
        private static Mutex singleInstanceMutex = null;

        [STAThread]
        public static void Main(string[] args) {
            bool createdNew;
            singleInstanceMutex = new Mutex(true, "GeminiQuotaMonitor_SingleInstance_Mutex", out createdNew);
            if (!createdNew) {
                return;
            }

            UpdateManager.CleanOldExecutable();
            SidecarRegistrar.EnsureRegistered();

            var app = new Application();
            app.Run(new MainWindow());
        }

        public static void ReleaseSingleInstanceMutex() {
            if (singleInstanceMutex != null) {
                try {
                    singleInstanceMutex.ReleaseMutex();
                } catch { }
                try {
                    singleInstanceMutex.Dispose();
                } catch { }
                singleInstanceMutex = null;
            }
        }
    }

    public class QuotaBucketData {
        public string BucketId = "";
        public string DisplayName = "";
        public string Description = "";
        public string Window = "";
        public double RemainingPercent = -1;
        public string ResetStr = "";
        public bool IsWeekly = false;
        public int SortOrder = 99;
    }

    public class QuotaGroupData {
        public string DisplayName = "";
        public string Description = "";
        public List<QuotaBucketData> Buckets = new List<QuotaBucketData>();
    }

    public class QuotaData {
        public List<QuotaGroupData> Groups = new List<QuotaGroupData>();
        public string PlanName = "";
        public int PromptCredits = 0;
        public int FlowCredits = 0;
        public string StatusMessage = "";
        public bool Success = false;
    }

    public class MainWindow : Window {
        // Vertical mode elements
        private FrameworkElement verticalContainer;
        private Grid verticalHeaderGrid;
        private TextBlock txtHeader;
        private StackPanel quotaPanel;
        private StackPanel offlinePanel;
        private Border updateBannerV;
        private TextBlock updateBannerTextV;
        private TextBlock txtFooter;
        private Border pinBtnV;
        private TextBlock pinTbV;
        private Border updateBtnV;
        private TextBlock updateTbV;
        private Border toggleBtnV;

        // Horizontal mode elements
        private FrameworkElement horizontalContainer;
        private StackPanel quotaPanelH;
        private StackPanel offlinePanelH;
        private StackPanel statusPanelH;
        private TextBlock txtFooterH;
        private Border pinBtnH;
        private TextBlock pinTbH;
        private Border updateBtnH;
        private TextBlock updateTbH;
        private Border toggleBtnH;

        // Common controls & State
        private Border outerBorder;
        private DispatcherTimer timer;
        private DispatcherTimer windowWatchTimer;
        private DispatcherTimer updateTimer;
        private bool isFetching = false;
        private bool isCheckingUpdate = false;
        private bool isApplyingUpdate = false;
        private DateTime lastFetchTime = DateTime.MinValue;
        private QuotaData currentData = null;
        private string localAppVersion = UpdateManager.DefaultAppVersion;
        private UpdateManager.UpdateStatus pendingUpdateStatus = null;
        private UpdateManager.UpdateConfig pendingUpdateConfig = null;

        private bool isHorizontalMode = false;
        private bool isResizing = false;
        private double dragOffsetX = 0;
        private const double HORIZONTAL_THRESHOLD = 320.0;
        private const double MIN_HORIZONTAL_WIDTH = 420.0;
        private const double VERTICAL_WIDTH = 244.0;
        private const double DEFAULT_HORIZONTAL_WIDTH = 670.0;
        private const double HORIZONTAL_STATUS_THRESHOLD = 810.0;
        private const int QUOTA_REFRESH_INTERVAL_SECONDS = 30;

        private bool antigravityEverSeen = false;
        private int missingWindowTicks = 0;
        private static List<IntPtr> activeAntigravityHwnds = new List<IntPtr>();
        private static HashSet<uint> knownAntigravityPids = new HashSet<uint>();

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr OpenDesktop(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr hDesktop);
        [DllImport("user32.dll")]
        private static extern bool EnumDesktopWindows(IntPtr hDesktop, EnumWindowsProc lpfn, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        public MainWindow() {
            localAppVersion = UpdateManager.GetLocalAppVersion(UpdateManager.GetAppDirectory());

            Title = "Gemini Quota Monitor";
            Width = VERTICAL_WIDTH;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.NoResize;

            try {
                var exePath = Process.GetCurrentProcess().MainModule.FileName;
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath)) {
                    if (icon != null) {
                        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            icon.Handle,
                            Int32Rect.Empty,
                            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    }
                }
            } catch { }

            Loaded += (s, e) => {
                var workArea = SystemParameters.WorkArea;
                Left = workArea.Left + 14;
                Top = workArea.Bottom - ActualHeight - 14;
            };

            SizeChanged += (s, e) => {
                if (isHorizontalMode && statusPanelH != null) {
                    statusPanelH.Visibility = ActualWidth >= HORIZONTAL_STATUS_THRESHOLD ? Visibility.Visible : Visibility.Collapsed;
                }
            };

            BuildUI();

            Closed += (s, e) => {
                try {
                    if (timer != null) timer.Stop();
                    if (windowWatchTimer != null) windowWatchTimer.Stop();
                    if (updateTimer != null) updateTimer.Stop();
                    Application.Current.Shutdown();
                } catch { }
            };

            if (HasOpenAntigravityWindow()) {
                antigravityEverSeen = true;
            }

            windowWatchTimer = new DispatcherTimer();
            windowWatchTimer.Interval = TimeSpan.FromMilliseconds(500);
            windowWatchTimer.Tick += (s, e) => CheckAntigravityLifecycle();
            windowWatchTimer.Start();

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(QUOTA_REFRESH_INTERVAL_SECONDS);
            timer.Tick += Timer_Tick;
            timer.Start();

            updateTimer = new DispatcherTimer();
            updateTimer.Interval = TimeSpan.FromHours(6);
            updateTimer.Tick += (s, e) => CheckForUpdatesAsync(true);
            updateTimer.Start();

            // Initial fetch
            TriggerRefresh();

            // Background update check 3 seconds after startup
            ThreadPool.QueueUserWorkItem(_ => {
                Thread.Sleep(3000);
                try {
                    Dispatcher.BeginInvoke(new Action(() => CheckForUpdatesAsync(true)));
                } catch { }
            });
        }

        private Border CreateHeaderButton(string icon, string tooltip, Action onClick, Action<Border, TextBlock> onHover = null, Action<Border, TextBlock> onLeave = null) {
            var tb = new TextBlock {
                Text = icon,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 1, 3, 1),
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Child = tb
            };
            b.PreviewMouseLeftButtonDown += (s, e) => {
                e.Handled = true;
            };
            b.PreviewMouseLeftButtonUp += (s, e) => {
                e.Handled = true;
                onClick();
            };
            b.MouseEnter += (s, e) => {
                b.Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                if (onHover != null) onHover(b, tb);
                else tb.Foreground = Brushes.White;
            };
            b.MouseLeave += (s, e) => {
                b.Background = Brushes.Transparent;
                if (onLeave != null) onLeave(b, tb);
                else tb.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            };
            return b;
        }

        private Border CreateUpdateHeaderButton(out TextBlock iconTextBlock) {
            Border btn = CreateHeaderButton(
                "⬆",
                "Nach Updates suchen (v" + localAppVersion + ")",
                () => OnUpdateButtonClicked(),
                (b, tb) => {
                    bool hasUpdate = pendingUpdateStatus != null && pendingUpdateStatus.UpdateAvailable;
                    b.Background = hasUpdate
                        ? new SolidColorBrush(Color.FromArgb(80, 34, 197, 94))
                        : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                    tb.Foreground = hasUpdate
                        ? new SolidColorBrush(Color.FromRgb(187, 247, 208))
                        : Brushes.White;
                },
                (b, tb) => {
                    ApplyUpdateButtonAppearance(b, tb);
                });
            iconTextBlock = (TextBlock)btn.Child;
            ApplyUpdateButtonAppearance(btn, iconTextBlock);
            return btn;
        }

        private void ApplyUpdateButtonAppearance(Border btn, TextBlock tb) {
            if (btn == null || tb == null) return;
            bool hasUpdate = pendingUpdateStatus != null && pendingUpdateStatus.UpdateAvailable;
            if (hasUpdate) {
                btn.Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94));
                btn.BorderBrush = new SolidColorBrush(Color.FromArgb(140, 34, 197, 94));
                btn.BorderThickness = new Thickness(1);
                tb.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94)); // #22C55E
                btn.ToolTip = string.Format(
                    "Update verfügbar: v{0} → v{1} (Klicken zum Aktualisieren)",
                    pendingUpdateStatus.LocalVersion,
                    pendingUpdateStatus.RemoteVersion);
            } else {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = Brushes.Transparent;
                btn.BorderThickness = new Thickness(0);
                tb.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
                btn.ToolTip = "Nach Updates suchen (v" + localAppVersion + ")";
            }
        }

        private void UpdateUpdateUI() {
            ApplyUpdateButtonAppearance(updateBtnV, updateTbV);
            ApplyUpdateButtonAppearance(updateBtnH, updateTbH);

            if (updateBannerV != null && updateBannerTextV != null) {
                bool hasUpdate = pendingUpdateStatus != null && pendingUpdateStatus.UpdateAvailable;
                if (hasUpdate) {
                    updateBannerTextV.Text = string.Format("⬆ Update auf v{0} verfügbar", pendingUpdateStatus.RemoteVersion);
                    updateBannerV.ToolTip = string.Format(
                        "Installiert: v{0} · Verfügbar: v{1} (Klicken zum Aktualisieren)",
                        pendingUpdateStatus.LocalVersion,
                        pendingUpdateStatus.RemoteVersion);
                    updateBannerV.Visibility = Visibility.Visible;
                } else {
                    updateBannerV.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void OnUpdateButtonClicked() {
            if (isApplyingUpdate || isCheckingUpdate) return;
            if (pendingUpdateStatus != null && pendingUpdateStatus.UpdateAvailable) {
                PromptAndApplyUpdate(pendingUpdateStatus, pendingUpdateConfig);
                return;
            }
            CheckForUpdatesAsync(false);
        }

        private void CheckForUpdatesAsync(bool isSilent) {
            if (isCheckingUpdate || isApplyingUpdate) return;

            string appDir = UpdateManager.GetAppDirectory();
            UpdateManager.UpdateConfig config = UpdateManager.LoadUpdateConfig(appDir);
            if (isSilent && !config.Enabled) {
                return;
            }

            isCheckingUpdate = true;
            if (!isSilent && txtFooter != null) {
                txtFooter.Text = "Prüfe auf Updates...";
                if (txtFooterH != null) txtFooterH.Text = "Prüfe Updates...";
            }

            ThreadPool.QueueUserWorkItem(_ => {
                UpdateManager.UpdateStatus status = UpdateManager.CheckForUpdate(appDir, config);
                try {
                    Dispatcher.Invoke(new Action(() => {
                        isCheckingUpdate = false;
                        if (!isApplyingUpdate) {
                            UpdateFooterText();
                        }

                        if (status.Checked && status.UpdateAvailable) {
                            pendingUpdateStatus = status;
                            pendingUpdateConfig = config;
                            UpdateUpdateUI();
                            if (!isSilent) {
                                PromptAndApplyUpdate(status, config);
                            }
                        } else if (!isSilent) {
                            pendingUpdateStatus = status;
                            pendingUpdateConfig = config;
                            UpdateUpdateUI();

                            if (!status.Checked) {
                                MessageBox.Show(
                                    this,
                                    "Update-Prüfung derzeit nicht möglich:\n" + status.Reason,
                                    "Gemini Quota Monitor - Update-Prüfung",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Warning);
                            } else {
                                MessageBox.Show(
                                    this,
                                    "Gemini Quota Monitor ist mit Version v" + status.LocalVersion + " bereits auf dem neuesten Stand.",
                                    "Kein Update erforderlich",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            }
                        }
                    }));
                } catch {
                    isCheckingUpdate = false;
                }
            });
        }

        private void PromptAndApplyUpdate(UpdateManager.UpdateStatus status, UpdateManager.UpdateConfig config) {
            if (isApplyingUpdate || status == null || !status.UpdateAvailable) return;

            string msg = string.Format(
                "Eine neuere Version von Gemini Quota Monitor ist auf GitHub verfügbar!\n\n" +
                "Installierte Version: v{0}\n" +
                "Verfügbare Version:   v{1}\n\n" +
                "Möchten Sie das Update jetzt herunterladen und installieren?",
                status.LocalVersion,
                status.RemoteVersion);

            MessageBoxResult choice = MessageBox.Show(
                this,
                msg,
                "Gemini Quota Monitor - Update verfügbar",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (choice != MessageBoxResult.Yes) {
                return;
            }

            isApplyingUpdate = true;
            if (txtFooter != null) txtFooter.Text = "Installiere Update...";
            if (txtFooterH != null) txtFooterH.Text = "Installiere Update...";

            string appDir = UpdateManager.GetAppDirectory();
            UpdateManager.UpdateConfig effectiveConfig = config ?? UpdateManager.LoadUpdateConfig(appDir);

            ThreadPool.QueueUserWorkItem(_ => {
                UpdateManager.UpdateApplyResult result = UpdateManager.ApplyUpdate(status, effectiveConfig, appDir);
                try {
                    Dispatcher.Invoke(new Action(() => {
                        isApplyingUpdate = false;
                        if (result.Success) {
                            try {
                                if (timer != null) timer.Stop();
                                if (windowWatchTimer != null) windowWatchTimer.Stop();
                                if (updateTimer != null) updateTimer.Stop();
                            } catch { }

                            UpdateManager.RestartApplication(appDir);

                            try {
                                Close();
                                Application.Current.Shutdown();
                            } catch { }
                            try {
                                Environment.Exit(0);
                            } catch { }
                        } else {
                            UpdateFooterText();
                            MessageBox.Show(
                                this,
                                "Das Update ist fehlgeschlagen:\n" + result.Message,
                                "Gemini Quota Monitor - Update-Fehler",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                        }
                    }));
                } catch {
                    isApplyingUpdate = false;
                }
            });
        }

        private void BuildUI() {
            outerBorder = new Border {
                Background = new SolidColorBrush(Color.FromRgb(24, 24, 27)), // #18181B
                BorderBrush = new SolidColorBrush(Color.FromRgb(45, 45, 52)), // #2D2D34
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 2, 6),
                Effect = new DropShadowEffect {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.45
                }
            };

            // Allow dragging window anywhere on the background
            outerBorder.MouseLeftButtonDown += (s, e) => {
                if (isResizing) return;
                if (e.ClickCount == 2) {
                    if (isHorizontalMode) {
                        e.Handled = true;
                        ToggleLayoutMode();
                    } else if (verticalHeaderGrid != null) {
                        Point pos = e.GetPosition(outerBorder);
                        if (pos.Y <= outerBorder.Padding.Top + verticalHeaderGrid.ActualHeight) {
                            e.Handled = true;
                            ToggleLayoutMode();
                        }
                    }
                    return;
                }
                if (e.LeftButton == MouseButtonState.Pressed) {
                    DragMove();
                }
            };

            verticalContainer = BuildVerticalUI();
            horizontalContainer = BuildHorizontalUI();

            var contentGrid = new Grid();
            contentGrid.Children.Add(verticalContainer);
            contentGrid.Children.Add(horizontalContainer);

            var rootGrid = new Grid();
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(contentGrid, 0);
            rootGrid.Children.Add(contentGrid);

            var resizeGrip = BuildResizeGrip();
            Grid.SetColumn(resizeGrip, 1);
            rootGrid.Children.Add(resizeGrip);

            outerBorder.Child = rootGrid;
            Content = outerBorder;
        }

        private FrameworkElement BuildVerticalUI() {
            var rootStack = new StackPanel();

            // --- HEADER ---
            var headerGrid = new Grid {
                Margin = new Thickness(0, 0, 0, 4),
                Background = Brushes.Transparent
            };
            verticalHeaderGrid = headerGrid;
            headerGrid.MouseLeftButtonDown += (s, e) => {
                if (e.ClickCount == 2) {
                    e.Handled = true;
                    ToggleLayoutMode();
                }
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            txtHeader = new TextBlock {
                Text = "Antigravity Usage",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170)), // #A1A1AA
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Gemini Quota Monitor v" + localAppVersion + " (Doppelklick: Ansicht wechseln)"
            };
            Grid.SetColumn(txtHeader, 0);
            headerGrid.Children.Add(txtHeader);

            var controlsStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            controlsStack.PreviewMouseLeftButtonDown += (s, e) => { e.Handled = true; };

            // Pin button
            pinBtnV = CreateHeaderButton("📌", "Immer im Vordergrund (Aktiv)", () => {
                Topmost = !Topmost;
                UpdatePinButtons();
            });
            pinTbV = (TextBlock)pinBtnV.Child;
            controlsStack.Children.Add(pinBtnV);

            // Update button
            updateBtnV = CreateUpdateHeaderButton(out updateTbV);
            controlsStack.Children.Add(updateBtnV);

            // Refresh button
            var refreshBtnV = CreateHeaderButton("🔄", "Jetzt aktualisieren", () => {
                TriggerRefresh();
            });
            controlsStack.Children.Add(refreshBtnV);

            // Toggle view button
            toggleBtnV = CreateHeaderButton("↔", "Zu Zeilen-Ansicht wechseln (oder rechts ziehen)", () => {
                ToggleLayoutMode();
            });
            controlsStack.Children.Add(toggleBtnV);

            // Close button
            var closeBtnV = CreateHeaderButton("✕", "Schließen", () => {
                Close();
            }, (b, tb) => {
                b.Background = new SolidColorBrush(Color.FromArgb(60, 239, 68, 68));
                tb.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }, (b, tb) => {
                b.Background = Brushes.Transparent;
                tb.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            });
            controlsStack.Children.Add(closeBtnV);

            Grid.SetColumn(controlsStack, 1);
            headerGrid.Children.Add(controlsStack);
            rootStack.Children.Add(headerGrid);

            // --- QUOTA PANEL (When Antigravity is connected, dynamically populated per usage group) ---
            quotaPanel = new StackPanel();
            quotaPanel.Children.Add(new TextBlock {
                Text = "Lade Nutzungsdaten...",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromRgb(138, 138, 142)),
                Margin = new Thickness(0, 2, 0, 4)
            });

            rootStack.Children.Add(quotaPanel);

            // --- OFFLINE / MISSING PANEL (When Antigravity is not detected) ---
            offlinePanel = new StackPanel { Margin = new Thickness(0, 2, 0, 3), Visibility = Visibility.Collapsed };

            var lblOffline = new TextBlock {
                Text = "Antigravity nicht gefunden",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)), // #F87171 soft red
                Margin = new Thickness(0, 0, 0, 1)
            };
            offlinePanel.Children.Add(lblOffline);

            var lblDesc = new TextBlock {
                Text = "Installation fehlt oder App geschlossen.",
                FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170)),
                Margin = new Thickness(0, 0, 0, 4)
            };
            offlinePanel.Children.Add(lblDesc);

            // Clickable Download Link Button
            var linkBorder = new Border {
                Background = new SolidColorBrush(Color.FromArgb(40, 59, 130, 246)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 3, 6, 3),
                Cursor = Cursors.Hand,
                ToolTip = "Öffnet https://antigravity.google im Browser"
            };

            var linkStack = new StackPanel { Orientation = Orientation.Horizontal };
            linkStack.Children.Add(new TextBlock {
                Text = "📥 ",
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            });
            var linkText = new TextBlock {
                Text = "Antigravity herunterladen ↗",
                FontSize = 10,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250)),
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            linkStack.Children.Add(linkText);
            linkBorder.Child = linkStack;

            linkBorder.PreviewMouseLeftButtonDown += (s, e) => e.Handled = true;
            linkBorder.PreviewMouseLeftButtonUp += (s, e) => {
                e.Handled = true;
                try {
                    Process.Start(new ProcessStartInfo("https://antigravity.google") { UseShellExecute = true });
                } catch {}
            };

            linkBorder.MouseEnter += (s, e) => {
                linkBorder.Background = new SolidColorBrush(Color.FromArgb(70, 59, 130, 246));
                linkText.Foreground = Brushes.White;
            };
            linkBorder.MouseLeave += (s, e) => {
                linkBorder.Background = new SolidColorBrush(Color.FromArgb(40, 59, 130, 246));
                linkText.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            };

            offlinePanel.Children.Add(linkBorder);
            rootStack.Children.Add(offlinePanel);

            // --- UPDATE BANNER (Vertical mode, shown only when an update is available) ---
            updateBannerV = new Border {
                Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 2, 0, 3),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            updateBannerTextV = new TextBlock {
                Text = "⬆ Update verfügbar",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172)),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            updateBannerV.Child = updateBannerTextV;
            updateBannerV.PreviewMouseLeftButtonDown += (s, e) => e.Handled = true;
            updateBannerV.PreviewMouseLeftButtonUp += (s, e) => {
                e.Handled = true;
                if (pendingUpdateStatus != null && pendingUpdateStatus.UpdateAvailable) {
                    PromptAndApplyUpdate(pendingUpdateStatus, pendingUpdateConfig);
                }
            };
            updateBannerV.MouseEnter += (s, e) => {
                updateBannerV.Background = new SolidColorBrush(Color.FromArgb(75, 34, 197, 94));
                updateBannerTextV.Foreground = Brushes.White;
            };
            updateBannerV.MouseLeave += (s, e) => {
                updateBannerV.Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94));
                updateBannerTextV.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
            };
            rootStack.Children.Add(updateBannerV);

            // --- FOOTER ---
            txtFooter = new TextBlock {
                Text = "Verbindung wird hergestellt...",
                FontSize = 8.5,
                Foreground = new SolidColorBrush(Color.FromRgb(82, 82, 91)), // #52525B
                Margin = new Thickness(0, 1, 0, 0)
            };
            rootStack.Children.Add(txtFooter);

            return rootStack;
        }

        private FrameworkElement BuildHorizontalUI() {
            var hGrid = new Grid {
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent
            };
            hGrid.MouseLeftButtonDown += (s, e) => {
                if (e.ClickCount == 2) {
                    e.Handled = true;
                    ToggleLayoutMode();
                }
            };
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 0: Title
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 1: Div
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 2: Quotas / Offline
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 3: Status / Footer
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // 4: Buttons

            // 0: Title
            var titleStack = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
                ToolTip = "Gemini Quota Monitor v" + localAppVersion + " (Doppelklick: Ansicht wechseln)"
            };
            titleStack.Children.Add(new TextBlock {
                Text = "✦",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(titleStack, 0);
            hGrid.Children.Add(titleStack);

            // 1: Divider
            var div1 = CreateDivider();
            div1.Margin = new Thickness(0, 0, 7, 0);
            Grid.SetColumn(div1, 1);
            hGrid.Children.Add(div1);

            // 2: Content Area (Quota Panel & Offline Panel)
            var centerContainer = new Grid { VerticalAlignment = VerticalAlignment.Center };

            // 2a: Quota Panel Horizontal (All usage groups dynamically placed one after another)
            quotaPanelH = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            quotaPanelH.Children.Add(new TextBlock {
                Text = "Laden...",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(113, 113, 122)),
                VerticalAlignment = VerticalAlignment.Center
            });

            centerContainer.Children.Add(quotaPanelH);

            // 2b: Offline Panel Horizontal
            offlinePanelH = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            offlinePanelH.Children.Add(new TextBlock {
                Text = "⚠️ Antigravity fehlt",
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            var linkBorderH = new Border {
                Background = new SolidColorBrush(Color.FromArgb(40, 59, 130, 246)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Cursor = Cursors.Hand,
                ToolTip = "Öffnet https://antigravity.google im Browser"
            };
            var linkTextH = new TextBlock {
                Text = "Download ↗",
                FontSize = 9.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250)),
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            linkBorderH.Child = linkTextH;
            linkBorderH.PreviewMouseLeftButtonDown += (s, e) => e.Handled = true;
            linkBorderH.PreviewMouseLeftButtonUp += (s, e) => {
                e.Handled = true;
                try {
                    Process.Start(new ProcessStartInfo("https://antigravity.google") { UseShellExecute = true });
                } catch {}
            };
            linkBorderH.MouseEnter += (s, e) => {
                linkBorderH.Background = new SolidColorBrush(Color.FromArgb(70, 59, 130, 246));
                linkTextH.Foreground = Brushes.White;
            };
            linkBorderH.MouseLeave += (s, e) => {
                linkBorderH.Background = new SolidColorBrush(Color.FromArgb(40, 59, 130, 246));
                linkTextH.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
            };
            offlinePanelH.Children.Add(linkBorderH);
            centerContainer.Children.Add(offlinePanelH);

            Grid.SetColumn(centerContainer, 2);
            hGrid.Children.Add(centerContainer);

            // 3: Status / Footer info
            statusPanelH = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var divStatusH = CreateDivider();
            divStatusH.Margin = new Thickness(7, 0, 7, 0);
            statusPanelH.Children.Add(divStatusH);

            txtFooterH = new TextBlock {
                Text = "...",
                FontSize = 9,
                Foreground = new SolidColorBrush(Color.FromRgb(82, 82, 91)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            statusPanelH.Children.Add(txtFooterH);
            Grid.SetColumn(statusPanelH, 3);
            hGrid.Children.Add(statusPanelH);

            // 4: Buttons
            var buttonsStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            buttonsStack.PreviewMouseLeftButtonDown += (s, e) => e.Handled = true;

            pinBtnH = CreateHeaderButton("📌", "Immer im Vordergrund (Aktiv)", () => {
                Topmost = !Topmost;
                UpdatePinButtons();
            });
            pinTbH = (TextBlock)pinBtnH.Child;
            buttonsStack.Children.Add(pinBtnH);

            updateBtnH = CreateUpdateHeaderButton(out updateTbH);
            buttonsStack.Children.Add(updateBtnH);

            var refreshBtnH = CreateHeaderButton("🔄", "Jetzt aktualisieren", () => {
                TriggerRefresh();
            });
            buttonsStack.Children.Add(refreshBtnH);

            toggleBtnH = CreateHeaderButton("↔", "Zu Kompakt-Ansicht wechseln", () => {
                ToggleLayoutMode();
            });
            buttonsStack.Children.Add(toggleBtnH);

            var closeBtnH = CreateHeaderButton("✕", "Schließen", () => {
                Close();
            }, (b, tb) => {
                b.Background = new SolidColorBrush(Color.FromArgb(60, 239, 68, 68));
                tb.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }, (b, tb) => {
                b.Background = Brushes.Transparent;
                tb.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            });
            buttonsStack.Children.Add(closeBtnH);

            Grid.SetColumn(buttonsStack, 4);
            hGrid.Children.Add(buttonsStack);

            hGrid.Visibility = Visibility.Collapsed;
            return hGrid;
        }

        private Border BuildResizeGrip() {
            var grip = new Border {
                Width = 10,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeWE,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(1, 0, 0, 0),
                ToolTip = "Ziehen: Größe anpassen / Modus umschalten (Doppelklick: Umschalten)"
            };

            var gripBar = new Rectangle {
                Width = 2,
                Height = 14,
                RadiusX = 1,
                RadiusY = 1,
                Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            grip.Child = gripBar;

            grip.MouseEnter += (s, e) => gripBar.Fill = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
            grip.MouseLeave += (s, e) => {
                if (!isResizing) gripBar.Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            };

            grip.PreviewMouseLeftButtonDown += (s, e) => {
                if (e.ClickCount == 2) {
                    e.Handled = true;
                    ToggleLayoutMode();
                    return;
                }
                isResizing = true;
                dragOffsetX = ActualWidth - e.GetPosition(this).X;
                gripBar.Fill = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
                grip.CaptureMouse();
                e.Handled = true;
            };

            grip.PreviewMouseMove += (s, e) => {
                if (isResizing) {
                    double targetWidth = e.GetPosition(this).X + dragOffsetX;

                    if (targetWidth >= HORIZONTAL_THRESHOLD) {
                        if (!isHorizontalMode) {
                            SetLayoutMode(true);
                        }
                        Width = Math.Max(MIN_HORIZONTAL_WIDTH, targetWidth);
                    } else {
                        if (isHorizontalMode) {
                            SetLayoutMode(false);
                        }
                        Width = VERTICAL_WIDTH;
                    }
                    e.Handled = true;
                }
            };

            grip.PreviewMouseLeftButtonUp += (s, e) => {
                if (isResizing) {
                    isResizing = false;
                    gripBar.Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                    grip.ReleaseMouseCapture();
                    e.Handled = true;
                }
            };

            grip.LostMouseCapture += (s, e) => {
                isResizing = false;
                gripBar.Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            };

            return grip;
        }

        private Rectangle CreateDivider() {
            return new Rectangle {
                Width = 1,
                Height = 14,
                Fill = new SolidColorBrush(Color.FromRgb(46, 46, 54)),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private void SetLayoutMode(bool horizontal) {
            if (isHorizontalMode == horizontal) return;
            isHorizontalMode = horizontal;

            double currentBottom = Top + ActualHeight;

            if (isHorizontalMode) {
                verticalContainer.Visibility = Visibility.Collapsed;
                horizontalContainer.Visibility = Visibility.Visible;
                outerBorder.Padding = new Thickness(8, 4, 2, 4);
                outerBorder.CornerRadius = new CornerRadius(7);
                if (Width < MIN_HORIZONTAL_WIDTH) {
                    Width = DEFAULT_HORIZONTAL_WIDTH;
                }
            } else {
                horizontalContainer.Visibility = Visibility.Collapsed;
                verticalContainer.Visibility = Visibility.Visible;
                outerBorder.Padding = new Thickness(10, 6, 2, 6);
                outerBorder.CornerRadius = new CornerRadius(8);
                Width = VERTICAL_WIDTH;
            }

            UpdateLayout();

            // Re-anchor bottom & keep within screen bounds
            var workArea = SystemParameters.WorkArea;
            double newTop = currentBottom - ActualHeight;
            if (newTop + ActualHeight > workArea.Bottom) {
                newTop = workArea.Bottom - ActualHeight - 14;
            }
            if (newTop < workArea.Top) {
                newTop = workArea.Top + 14;
            }
            Top = newTop;

            if (Left + ActualWidth > workArea.Right) {
                Left = Math.Max(workArea.Left + 14, workArea.Right - ActualWidth - 14);
            }
        }

        private void ToggleLayoutMode() {
            SetLayoutMode(!isHorizontalMode);
        }

        private void UpdatePinButtons() {
            if (pinTbV != null) pinTbV.Opacity = Topmost ? 1.0 : 0.35;
            if (pinTbH != null) pinTbH.Opacity = Topmost ? 1.0 : 0.35;
            string tt = Topmost ? "Immer im Vordergrund (Aktiv)" : "Immer im Vordergrund (Inaktiv)";
            if (pinBtnV != null) pinBtnV.ToolTip = tt;
            if (pinBtnH != null) pinBtnH.ToolTip = tt;
        }

        private Grid CreateMetricRow(string defaultTitle, string defaultSubtitle, out TextBlock lblTitle, out TextBlock lblSubtitle, out TextBlock lblPct, out WpfPath arcPath) {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lblTitle = new TextBlock {
                Text = defaultTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(228, 228, 231)), // #E4E4E7
                LineHeight = 14
            };
            leftStack.Children.Add(lblTitle);

            lblSubtitle = new TextBlock {
                Text = defaultSubtitle,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(138, 138, 142)), // #8A8A8E
                Margin = new Thickness(0, 1, 0, 0)
            };
            leftStack.Children.Add(lblSubtitle);
            Grid.SetColumn(leftStack, 0);
            grid.Children.Add(leftStack);

            var rightStack = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };

            lblPct = new TextBlock {
                Text = "--%",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(228, 228, 231)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            rightStack.Children.Add(lblPct);

            // Ring container
            var ringGrid = new Grid {
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Background circle track
            var bgCircle = new Ellipse {
                Width = 15,
                Height = 15,
                Stroke = new SolidColorBrush(Color.FromRgb(46, 46, 54)), // #2E2E36
                StrokeThickness = 1.8
            };
            ringGrid.Children.Add(bgCircle);

            // Foreground progress arc
            arcPath = new WpfPath {
                Stroke = new SolidColorBrush(Color.FromRgb(90, 143, 83)), // #5A8F53 green
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            ringGrid.Children.Add(arcPath);

            rightStack.Children.Add(ringGrid);
            Grid.SetColumn(rightStack, 1);
            grid.Children.Add(rightStack);

            return grid;
        }

        private void Timer_Tick(object sender, EventArgs e) {
            if (!CheckAntigravityLifecycle()) {
                return;
            }
            TriggerRefresh();
        }

        private bool CheckAntigravityLifecycle() {
            bool hasWindow = HasOpenAntigravityWindow();
            if (hasWindow) {
                antigravityEverSeen = true;
                missingWindowTicks = 0;
                return true;
            } else {
                if (antigravityEverSeen) {
                    missingWindowTicks++;
                    if (missingWindowTicks >= 2) {
                        try {
                            if (timer != null) timer.Stop();
                            if (windowWatchTimer != null) windowWatchTimer.Stop();
                            if (updateTimer != null) updateTimer.Stop();
                            Close();
                            Application.Current.Shutdown();
                        } catch { }
                        try {
                            Environment.Exit(0);
                        } catch { }
                    }
                    return false;
                }
                return false;
            }
        }

        public static bool HasOpenAntigravityWindow() {
            try {
                // Fast path: check cached Antigravity window handles (takes ~10ns, zero allocations)
                for (int i = activeAntigravityHwnds.Count - 1; i >= 0; i--) {
                    IntPtr hWnd = activeAntigravityHwnds[i];
                    if (IsWindow(hWnd) && IsWindowVisible(hWnd) && GetWindowTextLength(hWnd) > 0) {
                        return true;
                    }
                    activeAntigravityHwnds.RemoveAt(i);
                }

                // Slow path: only runs when previously cached handles were closed or not yet discovered
                EnumWindowsProc callback = (hWnd, lParam) => {
                    if (!IsWindowVisible(hWnd)) return true;
                    if (GetWindowTextLength(hWnd) <= 0) return true;

                    var sbClass = new StringBuilder(64);
                    GetClassName(hWnd, sbClass, sbClass.Capacity);
                    if (sbClass.ToString() != "Chrome_WidgetWin_1") return true;

                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (pid == 0) return true;

                    bool isAg = false;
                    if (knownAntigravityPids.Contains(pid)) {
                        isAg = true;
                    } else {
                        try {
                            using (var p = Process.GetProcessById((int)pid)) {
                                string pName = p.ProcessName;
                                if (pName.StartsWith("Antigravity", StringComparison.OrdinalIgnoreCase)) {
                                    knownAntigravityPids.Add(pid);
                                    isAg = true;
                                }
                            }
                        } catch { }
                    }

                    if (isAg) {
                        activeAntigravityHwnds.Add(hWnd);
                    }
                    return true;
                };

                EnumWindows(callback, IntPtr.Zero);

                if (activeAntigravityHwnds.Count == 0) {
                    IntPtr hDesk = OpenDesktop("Default", 0, false, 0x0041);
                    if (hDesk != IntPtr.Zero) {
                        try {
                            EnumDesktopWindows(hDesk, callback, IntPtr.Zero);
                        } finally {
                            CloseDesktop(hDesk);
                        }
                    }
                }

                return activeAntigravityHwnds.Count > 0;
            } catch {
                return false;
            }
        }

        private void UpdateFooterText() {
            if (currentData != null && currentData.Success) {
                string timeStr = lastFetchTime != DateTime.MinValue ? lastFetchTime.ToString("HH:mm") : "--:--";
                string planPart = !string.IsNullOrEmpty(currentData.PlanName) ? currentData.PlanName.ToUpper() : "PRO";
                txtFooter.Text = string.Format("Update: {0} · {1} · {2}P / {3}F", timeStr, planPart, currentData.PromptCredits, currentData.FlowCredits);
                if (txtFooterH != null) {
                    txtFooterH.Text = string.Format("{0} · {1}P/{2}F ({3})", planPart, currentData.PromptCredits, currentData.FlowCredits, timeStr);
                }
            } else if (currentData != null && !currentData.Success) {
                txtFooter.Text = "Warte auf Antigravity...";
                if (txtFooterH != null) {
                    txtFooterH.Text = "Warte auf Antigravity...";
                }
            }
        }

        public void TriggerRefresh() {
            if (isFetching) return;
            isFetching = true;
            if (timer != null) {
                timer.Stop();
                timer.Start();
            }
            if (!isApplyingUpdate && !isCheckingUpdate) {
                txtFooter.Text = "Aktualisiere...";
                if (txtFooterH != null) txtFooterH.Text = "Aktualisiere...";
            }

            ThreadPool.QueueUserWorkItem(_ => {
                var data = AntigravityClient.FetchQuotaData();
                Dispatcher.Invoke(new Action(() => {
                    isFetching = false;
                    currentData = data;
                    lastFetchTime = DateTime.Now;
                    ApplyData(data);
                }));
            });
        }

        private void ApplyData(QuotaData data) {
            double prevBottom = Top + ActualHeight;
            bool shouldReanchorVertical = IsLoaded && !isHorizontalMode && ActualHeight > 0;

            if (!data.Success) {
                quotaPanel.Visibility = Visibility.Collapsed;
                offlinePanel.Visibility = Visibility.Visible;

                if (quotaPanelH != null) quotaPanelH.Visibility = Visibility.Collapsed;
                if (offlinePanelH != null) offlinePanelH.Visibility = Visibility.Visible;

                if (!isApplyingUpdate && !isCheckingUpdate) {
                    UpdateFooterText();
                }
                if (shouldReanchorVertical) {
                    ReanchorVerticalWindow(prevBottom);
                }
                return;
            }

            quotaPanel.Visibility = Visibility.Visible;
            offlinePanel.Visibility = Visibility.Collapsed;

            if (quotaPanelH != null) quotaPanelH.Visibility = Visibility.Visible;
            if (offlinePanelH != null) offlinePanelH.Visibility = Visibility.Collapsed;

            RenderVerticalQuotaGroups(data.Groups);
            RenderHorizontalQuotaGroups(data.Groups);

            if (!isApplyingUpdate && !isCheckingUpdate) {
                UpdateFooterText();
            }

            if (shouldReanchorVertical) {
                ReanchorVerticalWindow(prevBottom);
            }
        }

        private void ReanchorVerticalWindow(double previousBottom) {
            UpdateLayout();
            var workArea = SystemParameters.WorkArea;
            double newTop = previousBottom - ActualHeight;
            if (newTop + ActualHeight > workArea.Bottom) {
                newTop = workArea.Bottom - ActualHeight - 14;
            }
            if (newTop < workArea.Top) {
                newTop = workArea.Top + 14;
            }
            Top = newTop;
        }

        private void RenderVerticalQuotaGroups(List<QuotaGroupData> groups) {
            quotaPanel.Children.Clear();

            if (groups == null || groups.Count == 0) {
                quotaPanel.Children.Add(new TextBlock {
                    Text = "Keine Nutzungsdaten verfügbar",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(138, 138, 142)),
                    Margin = new Thickness(0, 2, 0, 4)
                });
                return;
            }

            for (int i = 0; i < groups.Count; i++) {
                QuotaGroupData group = groups[i];
                if (i > 0) {
                    quotaPanel.Children.Add(new Border {
                        Height = 1,
                        Background = new SolidColorBrush(Color.FromRgb(45, 45, 52)),
                        Margin = new Thickness(0, 4, 0, 5)
                    });
                }

                var groupHeader = new TextBlock {
                    Text = string.IsNullOrEmpty(group.DisplayName) ? "Usage" : group.DisplayName,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253)), // #93C5FD
                    Margin = new Thickness(0, 0, 0, 3)
                };
                if (!string.IsNullOrEmpty(group.Description)) {
                    groupHeader.ToolTip = group.Description;
                }
                quotaPanel.Children.Add(groupHeader);

                for (int j = 0; j < group.Buckets.Count; j++) {
                    QuotaBucketData bucket = group.Buckets[j];
                    TextBlock lblTitle;
                    TextBlock lblSubtitle;
                    TextBlock lblPct;
                    WpfPath arcPath;

                    string title = string.IsNullOrEmpty(bucket.DisplayName) ? bucket.BucketId : bucket.DisplayName;
                    string subtitle = bucket.RemainingPercent >= 0 ? bucket.ResetStr : "Nicht verfügbar";
                    var row = CreateMetricRow(title, subtitle, out lblTitle, out lblSubtitle, out lblPct, out arcPath);
                    row.Margin = new Thickness(0, 0, 0, j == group.Buckets.Count - 1 ? 2 : 4);
                    if (!string.IsNullOrEmpty(bucket.Description)) {
                        row.ToolTip = bucket.Description;
                    }

                    if (bucket.RemainingPercent >= 0) {
                        lblPct.Text = Math.Round(bucket.RemainingPercent) + "%";
                        UpdateRing(arcPath, bucket.RemainingPercent);
                    } else {
                        lblPct.Text = "--%";
                        arcPath.Data = null;
                    }

                    quotaPanel.Children.Add(row);
                }
            }
        }

        private void RenderHorizontalQuotaGroups(List<QuotaGroupData> groups) {
            if (quotaPanelH == null) return;
            quotaPanelH.Children.Clear();

            if (groups == null || groups.Count == 0) {
                quotaPanelH.Children.Add(new TextBlock {
                    Text = "Keine Daten",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(113, 113, 122)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                return;
            }

            for (int i = 0; i < groups.Count; i++) {
                QuotaGroupData group = groups[i];
                if (i > 0) {
                    var groupDiv = CreateDivider();
                    groupDiv.Margin = new Thickness(8, 0, 8, 0);
                    quotaPanelH.Children.Add(groupDiv);
                }

                var lblGroup = new TextBlock {
                    Text = GetShortGroupLabel(group.DisplayName),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253)), // #93C5FD
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                if (!string.IsNullOrEmpty(group.Description)) {
                    lblGroup.ToolTip = group.DisplayName + "\n" + group.Description;
                } else {
                    lblGroup.ToolTip = group.DisplayName;
                }
                quotaPanelH.Children.Add(lblGroup);

                for (int j = 0; j < group.Buckets.Count; j++) {
                    QuotaBucketData bucket = group.Buckets[j];
                    if (j > 0) {
                        quotaPanelH.Children.Add(new TextBlock {
                            Text = "·",
                            FontSize = 10.5,
                            Foreground = new SolidColorBrush(Color.FromRgb(82, 82, 91)),
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(5, 0, 5, 0)
                        });
                    }

                    var bucketStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    string bucketTooltip = string.IsNullOrEmpty(bucket.Description)
                        ? bucket.DisplayName
                        : bucket.DisplayName + "\n" + bucket.Description;
                    if (!string.IsNullOrEmpty(bucketTooltip)) {
                        bucketStack.ToolTip = bucketTooltip;
                    }

                    bucketStack.Children.Add(new TextBlock {
                        Text = GetShortBucketLabel(bucket),
                        FontSize = 10,
                        FontWeight = FontWeights.Medium,
                        Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170)),
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    var pctText = new TextBlock {
                        Text = bucket.RemainingPercent >= 0 ? Math.Round(bucket.RemainingPercent) + "%" : "--%",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(228, 228, 231)),
                        Margin = new Thickness(3, 0, 3, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    bucketStack.Children.Add(pctText);

                    var ringGrid = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
                    ringGrid.Children.Add(new Ellipse { Width = 14, Height = 14, Stroke = new SolidColorBrush(Color.FromRgb(46, 46, 54)), StrokeThickness = 1.8 });
                    var arcPath = new WpfPath { StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                    if (bucket.RemainingPercent >= 0) {
                        UpdateRing(arcPath, bucket.RemainingPercent, 14);
                    }
                    ringGrid.Children.Add(arcPath);
                    bucketStack.Children.Add(ringGrid);

                    bucketStack.Children.Add(new TextBlock {
                        Text = bucket.RemainingPercent >= 0 ? CleanResetString(bucket.ResetStr) : "N/A",
                        FontSize = 9.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(113, 113, 122)),
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    quotaPanelH.Children.Add(bucketStack);
                }
            }
        }

        private static string GetShortGroupLabel(string displayName) {
            if (string.IsNullOrWhiteSpace(displayName)) return "Usage";
            string trimmed = displayName.Trim();
            if (trimmed.IndexOf("Gemini", StringComparison.OrdinalIgnoreCase) >= 0) return "Gemini";
            bool hasClaude = trimmed.IndexOf("Claude", StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasGpt = trimmed.IndexOf("GPT", StringComparison.OrdinalIgnoreCase) >= 0;
            if (hasClaude && hasGpt) return "Claude/GPT";
            if (hasClaude) return "Claude";
            if (hasGpt) return "GPT";
            return trimmed.Length > 12 ? trimmed.Substring(0, 12) : trimmed;
        }

        private static string GetShortBucketLabel(QuotaBucketData bucket) {
            if (bucket == null) return "";
            if (string.Equals(bucket.Window, "5h", StringComparison.OrdinalIgnoreCase) ||
                bucket.BucketId.EndsWith("-5h", StringComparison.OrdinalIgnoreCase)) {
                return "5h";
            }
            if (bucket.IsWeekly ||
                string.Equals(bucket.Window, "weekly", StringComparison.OrdinalIgnoreCase) ||
                bucket.BucketId.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase)) {
                return "Wk";
            }
            if (!string.IsNullOrWhiteSpace(bucket.Window)) {
                return bucket.Window;
            }
            return string.IsNullOrWhiteSpace(bucket.DisplayName) ? bucket.BucketId : bucket.DisplayName;
        }

        private static string CleanResetString(string raw) {
            if (string.IsNullOrEmpty(raw)) return "N/A";
            return raw.Replace("Resets in ", "").Replace("Resets: ", "");
        }

        private void UpdateRing(WpfPath arcPath, double pct, double size = 15) {
            if (arcPath == null) return;
            var color = pct >= 30 ? Color.FromRgb(90, 143, 83)      // Green
                      : pct >= 15 ? Color.FromRgb(217, 119, 6)     // Amber
                      : Color.FromRgb(220, 38, 38);               // Red
            arcPath.Stroke = new SolidColorBrush(color);
            arcPath.Data = CreateArcGeometry(pct, size, 1.8);
        }

        public static Geometry CreateArcGeometry(double percentage, double size, double thickness) {
            if (percentage >= 99.5) {
                return new EllipseGeometry(new Point(size / 2, size / 2), (size - thickness) / 2, (size - thickness) / 2);
            }
            if (percentage <= 0.5) {
                return Geometry.Empty;
            }
            double radius = (size - thickness) / 2;
            Point center = new Point(size / 2, size / 2);
            double angle = (percentage / 100.0) * 360.0;
            double rad = (angle - 90) * Math.PI / 180.0;

            Point startPoint = new Point(center.X, center.Y - radius);
            Point endPoint = new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));

            bool isLargeArc = angle > 180.0;

            PathFigure figure = new PathFigure {
                StartPoint = startPoint,
                IsClosed = false
            };
            figure.Segments.Add(new ArcSegment(endPoint, new Size(radius, radius), 0, isLargeArc, SweepDirection.Clockwise, true));

            PathGeometry geom = new PathGeometry();
            geom.Figures.Add(figure);
            return geom;
        }
    }

    public static class AntigravityClient {
        private class AntigravityEndpoint {
            public int Pid;
            public int HttpPort;
            public string CsrfToken;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, int reserved);

        [StructLayout(LayoutKind.Sequential)]
        struct MIB_TCPROW_OWNER_PID {
            public uint state;
            public uint localAddr;
            public int localPort;
            public uint remoteAddr;
            public int remotePort;
            public int owningPid;
        }

        public static List<int> GetListeningPortsForPid(int pid) {
            var ports = new List<int>();
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, true, 2 /* AF_INET */, 5 /* TCP_TABLE_OWNER_PID_ALL */, 0);
            if (size == 0) return ports;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try {
                if (GetExtendedTcpTable(buffer, ref size, true, 2, 5, 0) == 0) {
                    int numEntries = Marshal.ReadInt32(buffer);
                    IntPtr rowPtr = (IntPtr)((long)buffer + 4);
                    int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));
                    for (int i = 0; i < numEntries; i++) {
                        var row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                        if (row.owningPid == pid && row.state == 2 /* LISTEN */) {
                            int port = ((row.localPort & 0xFF) << 8) | ((row.localPort >> 8) & 0xFF);
                            ports.Add(port);
                        }
                        rowPtr = (IntPtr)((long)rowPtr + rowSize);
                    }
                }
            } finally {
                Marshal.FreeHGlobal(buffer);
            }
            return ports;
        }

        private static List<Process> GetRunningLanguageServerProcesses() {
            var list = new List<Process>();
            string[] names = new string[] { "language_server", "language_server_windows_x64" };
            foreach (string procName in names) {
                try {
                    Process[] found = Process.GetProcessesByName(procName);
                    if (found != null) {
                        for (int i = 0; i < found.Length; i++) {
                            list.Add(found[i]);
                        }
                    }
                } catch { }
                if (list.Count > 0) break;
            }
            return list;
        }

        private static bool PingHttpPort(int port) {
            if (port < 1 || port > 65535) return false;
            try {
                var ping = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/");
                ping.Method = "GET";
                ping.Timeout = 800;
                ping.ReadWriteTimeout = 800;
                using (var resp = (HttpWebResponse)ping.GetResponse()) {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            } catch {
                return false;
            }
        }

        private static bool TryGetInt(Dictionary<string, object> dict, string key, out int value) {
            value = 0;
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return false;
            try {
                value = Convert.ToInt32(dict[key], System.Globalization.CultureInfo.InvariantCulture);
                return true;
            } catch {
                return int.TryParse(dict[key].ToString(), out value);
            }
        }

        private static int FindWorkingHttpPortForPid(int pid) {
            List<int> ports = GetListeningPortsForPid(pid);
            for (int i = 0; i < ports.Count; i++) {
                if (PingHttpPort(ports[i])) {
                    return ports[i];
                }
            }
            return -1;
        }

        private static AntigravityEndpoint TryDiscoverFromDaemonFiles(HashSet<int> runningPids, JavaScriptSerializer serializer) {
            try {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrEmpty(userProfile)) return null;

                string daemonDir = Path.Combine(Path.Combine(Path.Combine(userProfile, ".gemini"), "antigravity"), "daemon");
                if (!Directory.Exists(daemonDir)) return null;

                string[] files = Directory.GetFiles(daemonDir, "*.json");
                if (files == null || files.Length == 0) return null;

                Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));

                for (int i = 0; i < files.Length; i++) {
                    try {
                        string content = File.ReadAllText(files[i], Encoding.UTF8);
                        if (string.IsNullOrWhiteSpace(content)) continue;

                        var dict = serializer.Deserialize<Dictionary<string, object>>(content);
                        if (dict == null) continue;

                        int pid;
                        if (!TryGetInt(dict, "pid", out pid) || pid <= 0 || !runningPids.Contains(pid)) {
                            continue;
                        }

                        string csrf = dict.ContainsKey("csrfToken") && dict["csrfToken"] != null
                            ? dict["csrfToken"].ToString().Trim()
                            : "";
                        if (string.IsNullOrEmpty(csrf)) continue;

                        int httpPort;
                        if (TryGetInt(dict, "httpPort", out httpPort) && PingHttpPort(httpPort)) {
                            return new AntigravityEndpoint { Pid = pid, HttpPort = httpPort, CsrfToken = csrf };
                        }

                        int scannedPort = FindWorkingHttpPortForPid(pid);
                        if (scannedPort > 0) {
                            return new AntigravityEndpoint { Pid = pid, HttpPort = scannedPort, CsrfToken = csrf };
                        }
                    } catch { }
                }
            } catch { }
            return null;
        }

        private static AntigravityEndpoint TryDiscoverFromCommandLine(List<int> runningPids) {
            for (int i = 0; i < runningPids.Count; i++) {
                int pid = runningPids[i];
                string csrf = null;
                try {
                    using (var searcher = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + pid)) {
                        foreach (ManagementObject obj in searcher.Get()) {
                            string cmd = obj["CommandLine"] as string;
                            if (!string.IsNullOrEmpty(cmd)) {
                                var match = Regex.Match(cmd, @"--csrf_token\s+([a-f0-9-]+)");
                                if (match.Success) {
                                    csrf = match.Groups[1].Value;
                                    break;
                                }
                            }
                        }
                    }
                } catch { }

                if (string.IsNullOrEmpty(csrf)) continue;

                int port = FindWorkingHttpPortForPid(pid);
                if (port > 0) {
                    return new AntigravityEndpoint { Pid = pid, HttpPort = port, CsrfToken = csrf };
                }
            }
            return null;
        }

        private static string PostLanguageServerJson(int httpPort, string methodPath, string csrfToken) {
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + httpPort + methodPath);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Headers.Add("x-codeium-csrf-token", csrfToken);
            req.Timeout = 3000;
            req.ReadWriteTimeout = 3000;
            using (var s = req.GetRequestStream()) {
                byte[] b = Encoding.UTF8.GetBytes("{}");
                s.Write(b, 0, b.Length);
            }
            using (var resp = req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) {
                return r.ReadToEnd();
            }
        }

        private static bool ParseQuotaSummaryResponse(string json, JavaScriptSerializer serializer, QuotaData data) {
            if (string.IsNullOrEmpty(json)) return false;
            var dict = serializer.Deserialize<Dictionary<string, object>>(json);
            if (dict == null || !dict.ContainsKey("response") || !(dict["response"] is Dictionary<string, object>)) {
                return false;
            }
            var respObj = (Dictionary<string, object>)dict["response"];
            if (respObj.ContainsKey("groups") && respObj["groups"] is ArrayList) {
                var groups = (ArrayList)respObj["groups"];
                foreach (object item in groups) {
                    var g = item as Dictionary<string, object>;
                    if (g == null) continue;

                    string dName = g.ContainsKey("displayName") && g["displayName"] != null ? g["displayName"].ToString().Trim() : "";
                    string gDesc = g.ContainsKey("description") && g["description"] != null ? g["description"].ToString().Trim() : "";

                    if (!g.ContainsKey("buckets") || !(g["buckets"] is ArrayList)) continue;
                    var buckets = (ArrayList)g["buckets"];

                    var groupData = new QuotaGroupData {
                        DisplayName = string.IsNullOrEmpty(dName) ? "Usage" : dName,
                        Description = gDesc
                    };

                    int originalIndex = 0;
                    foreach (object bObj in buckets) {
                        var b = bObj as Dictionary<string, object>;
                        if (b == null) continue;

                        string bId = b.ContainsKey("bucketId") && b["bucketId"] != null ? b["bucketId"].ToString().Trim() : "";
                        string bName = b.ContainsKey("displayName") && b["displayName"] != null ? b["displayName"].ToString().Trim() : "";
                        string bDesc = b.ContainsKey("description") && b["description"] != null ? b["description"].ToString().Trim() : "";
                        string win = b.ContainsKey("window") && b["window"] != null ? b["window"].ToString().Trim() : "";
                        object remObj = b.ContainsKey("remainingFraction") ? b["remainingFraction"] : null;
                        string resetTime = b.ContainsKey("resetTime") && b["resetTime"] != null ? b["resetTime"].ToString().Trim() : "";

                        bool isFiveHour = string.Equals(win, "5h", StringComparison.OrdinalIgnoreCase)
                            || bId.EndsWith("-5h", StringComparison.OrdinalIgnoreCase);
                        bool isWeekly = string.Equals(win, "weekly", StringComparison.OrdinalIgnoreCase)
                            || bId.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase);

                        if (string.IsNullOrEmpty(bName)) {
                            bName = isFiveHour ? "Five Hour Limit Remaining"
                                  : isWeekly ? "Weekly Limit Remaining"
                                  : (!string.IsNullOrEmpty(bId) ? bId : "Limit Remaining");
                        }

                        var bucketData = new QuotaBucketData {
                            BucketId = bId,
                            DisplayName = bName,
                            Description = bDesc,
                            Window = win,
                            RemainingPercent = remObj != null ? ParseFraction(remObj) * 100.0 : -1,
                            ResetStr = FormatResetTime(resetTime, isWeekly),
                            IsWeekly = isWeekly,
                            SortOrder = (isFiveHour ? 0 : (isWeekly ? 100 : 200)) + originalIndex
                        };
                        groupData.Buckets.Add(bucketData);
                        originalIndex++;
                    }

                    if (groupData.Buckets.Count > 0) {
                        groupData.Buckets.Sort((a, b) => a.SortOrder.CompareTo(b.SortOrder));
                        data.Groups.Add(groupData);
                    }
                }
            }
            return true;
        }

        private static bool ParseUserStatusResponse(string json, JavaScriptSerializer serializer, QuotaData data) {
            if (string.IsNullOrEmpty(json)) return false;
            var dict = serializer.Deserialize<Dictionary<string, object>>(json);
            if (dict == null || !dict.ContainsKey("userStatus") || !(dict["userStatus"] is Dictionary<string, object>)) {
                return false;
            }
            var u = (Dictionary<string, object>)dict["userStatus"];
            if (u.ContainsKey("planStatus") && u["planStatus"] is Dictionary<string, object>) {
                var ps = (Dictionary<string, object>)u["planStatus"];
                if (ps.ContainsKey("availablePromptCredits") && ps["availablePromptCredits"] != null) {
                    int.TryParse(ps["availablePromptCredits"].ToString(), out data.PromptCredits);
                }
                if (ps.ContainsKey("availableFlowCredits") && ps["availableFlowCredits"] != null) {
                    int.TryParse(ps["availableFlowCredits"].ToString(), out data.FlowCredits);
                }
                if (ps.ContainsKey("planInfo") && ps["planInfo"] is Dictionary<string, object>) {
                    var pi = (Dictionary<string, object>)ps["planInfo"];
                    if (pi.ContainsKey("planName") && pi["planName"] != null) {
                        data.PlanName = pi["planName"].ToString();
                    }
                }
            }

            // Fallback if QuotaSummary returned no groups
            if (data.Groups.Count == 0 && u.ContainsKey("cascadeModelConfigData") && u["cascadeModelConfigData"] is Dictionary<string, object>) {
                var cm = (Dictionary<string, object>)u["cascadeModelConfigData"];
                if (cm.ContainsKey("clientModelConfigs") && cm["clientModelConfigs"] is ArrayList) {
                    var cfgs = (ArrayList)cm["clientModelConfigs"];
                    var seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (object item in cfgs) {
                        var c = item as Dictionary<string, object>;
                        if (c == null) continue;
                        string lbl = c.ContainsKey("label") && c["label"] != null ? c["label"].ToString() : "";
                        if (!c.ContainsKey("quotaInfo") || !(c["quotaInfo"] is Dictionary<string, object>)) continue;
                        var qi = (Dictionary<string, object>)c["quotaInfo"];
                        if (!qi.ContainsKey("remainingFraction")) continue;

                        string fallbackGroupName = null;
                        if (lbl.IndexOf("Gemini", StringComparison.OrdinalIgnoreCase) >= 0) {
                            fallbackGroupName = "Gemini Models";
                        } else if (lbl.IndexOf("Claude", StringComparison.OrdinalIgnoreCase) >= 0 || lbl.IndexOf("GPT", StringComparison.OrdinalIgnoreCase) >= 0) {
                            fallbackGroupName = "Claude and GPT models";
                        }

                        if (fallbackGroupName != null && seenGroups.Add(fallbackGroupName)) {
                            string resetRaw = qi.ContainsKey("resetTime") && qi["resetTime"] != null ? qi["resetTime"].ToString() : "";
                            var grp = new QuotaGroupData { DisplayName = fallbackGroupName };
                            grp.Buckets.Add(new QuotaBucketData {
                                BucketId = "fallback-5h",
                                DisplayName = "Five Hour Limit Remaining",
                                Window = "5h",
                                RemainingPercent = ParseFraction(qi["remainingFraction"]) * 100.0,
                                ResetStr = FormatResetTime(resetRaw, false),
                                IsWeekly = false,
                                SortOrder = 0
                            });
                            data.Groups.Add(grp);
                        }
                    }
                }
            }
            return true;
        }

        public static QuotaData FetchQuotaData() {
            var data = new QuotaData();
            List<Process> procs = null;
            try {
                procs = GetRunningLanguageServerProcesses();
                if (procs.Count == 0) {
                    data.StatusMessage = "Antigravity nicht gefunden";
                    return data;
                }

                var runningPidsList = new List<int>();
                var runningPidsSet = new HashSet<int>();
                for (int i = 0; i < procs.Count; i++) {
                    try {
                        int pId = procs[i].Id;
                        if (runningPidsSet.Add(pId)) {
                            runningPidsList.Add(pId);
                        }
                    } catch { }
                }

                var serializer = new JavaScriptSerializer();
                AntigravityEndpoint endpoint = TryDiscoverFromDaemonFiles(runningPidsSet, serializer);
                if (endpoint == null) {
                    endpoint = TryDiscoverFromCommandLine(runningPidsList);
                }

                if (endpoint == null) {
                    data.StatusMessage = "Antigravity Endpoint nicht gefunden";
                    return data;
                }

                bool quotaOk = false;
                bool statusOk = false;

                // 1. Quota Summary
                try {
                    string json = PostLanguageServerJson(endpoint.HttpPort, "/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary", endpoint.CsrfToken);
                    quotaOk = ParseQuotaSummaryResponse(json, serializer, data);
                } catch { }

                // 2. User Status (Plan, Credits, Fallback)
                try {
                    string json = PostLanguageServerJson(endpoint.HttpPort, "/exa.language_server_pb.LanguageServerService/GetUserStatus", endpoint.CsrfToken);
                    statusOk = ParseUserStatusResponse(json, serializer, data);
                } catch { }

                data.Success = quotaOk || statusOk;
                if (!data.Success) {
                    data.StatusMessage = "Keine Quota-Antwort von Antigravity";
                }
                return data;
            } catch (Exception ex) {
                data.StatusMessage = "Fehler: " + ex.Message;
                return data;
            } finally {
                if (procs != null) {
                    for (int i = 0; i < procs.Count; i++) {
                        try { procs[i].Dispose(); } catch { }
                    }
                }
            }
        }

        private static double ParseFraction(object val) {
            if (val == null) return 0;
            try {
                return Convert.ToDouble(val, System.Globalization.CultureInfo.InvariantCulture);
            } catch {
                double d = 0;
                if (double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out d)) {
                    return d;
                }
                double.TryParse(val.ToString(), out d);
                return d;
            }
        }

        private static string FormatResetTime(string utcStr, bool isWeekly) {
            if (string.IsNullOrEmpty(utcStr)) return "Resets: N/A";
            try {
                DateTime dt = DateTime.Parse(utcStr, null, System.Globalization.DateTimeStyles.AdjustToUniversal).ToLocalTime();
                TimeSpan diff = dt - DateTime.Now;
                if (diff.TotalSeconds <= 0) return "Resets now";

                if (isWeekly || diff.TotalDays >= 1.0) {
                    int days = (int)Math.Floor(diff.TotalDays);
                    int hours = diff.Hours;
                    if (days > 0) {
                        return string.Format("Resets in {0}d {1}h", days, hours);
                    } else {
                        return string.Format("Resets in {0}h {1}m", hours, diff.Minutes);
                    }
                } else {
                    int hours = (int)Math.Floor(diff.TotalHours);
                    int mins = diff.Minutes;
                    if (hours > 0) {
                        return string.Format("Resets in {0}h {1}m", hours, mins);
                    } else {
                        return string.Format("Resets in {0}m", mins);
                    }
                }
            } catch {
                return "Resets: " + utcStr;
            }
        }
    }

    public static class SidecarRegistrar {
        private const string SidecarFolderName = "gemini-quota-monitor";
        private const string SidecarFileName = "sidecar.json";
        private const string DefaultRestartPolicy = "on-failure";
        private const string DefaultDescription = "Gemini Quota Monitor Desktop Widget";

        public static void EnsureRegistered() {
            try {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(userProfile)) return;

                string exePath = GetCurrentExecutablePath();
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return;
                if (exePath.EndsWith(".old", StringComparison.OrdinalIgnoreCase)) return;

                string sidecarDir = Path.Combine(
                    userProfile,
                    ".gemini",
                    "config",
                    "sidecars",
                    SidecarFolderName);
                string sidecarFile = Path.Combine(sidecarDir, SidecarFileName);

                if (IsAlreadyRegisteredForPath(sidecarFile, exePath)) {
                    return;
                }

                Directory.CreateDirectory(sidecarDir);
                string json = BuildSidecarJson(exePath);
                File.WriteAllText(sidecarFile, json, new UTF8Encoding(false));
            } catch (IOException ex) {
                Debug.WriteLine("Sidecar-Registrierung fehlgeschlagen (I/O): " + ex.Message);
            } catch (UnauthorizedAccessException ex) {
                Debug.WriteLine("Sidecar-Registrierung fehlgeschlagen (Berechtigung): " + ex.Message);
            }
        }

        private static string GetCurrentExecutablePath() {
            try {
                string path = Process.GetCurrentProcess().MainModule.FileName;
                return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
            } catch (Exception) {
                return null;
            }
        }

        private static bool IsAlreadyRegisteredForPath(string sidecarFile, string expectedExePath) {
            if (!File.Exists(sidecarFile)) return false;

            try {
                string rawJson = File.ReadAllText(sidecarFile, Encoding.UTF8);
                var serializer = new JavaScriptSerializer();
                var parsed = serializer.DeserializeObject(rawJson) as Dictionary<string, object>;
                if (parsed == null || !parsed.ContainsKey("command")) return false;

                string existingCommand = parsed["command"] as string;
                if (string.IsNullOrWhiteSpace(existingCommand)) return false;

                return string.Equals(
                    Path.GetFullPath(existingCommand),
                    Path.GetFullPath(expectedExePath),
                    StringComparison.OrdinalIgnoreCase);
            } catch (Exception) {
                return false;
            }
        }

        private static string BuildSidecarJson(string exePath) {
            var serializer = new JavaScriptSerializer();
            string escapedCommand = serializer.Serialize(exePath);
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"command\": " + escapedCommand + ",");
            sb.AppendLine("  \"args\": [],");
            sb.AppendLine("  \"restart_policy\": \"" + DefaultRestartPolicy + "\",");
            sb.AppendLine("  \"description\": \"" + DefaultDescription + "\"");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    public static class UpdateManager {
        public const string VersionFileName = "VERSION";
        private const string FallbackAppVersion = "0.0";
        public static readonly string DefaultAppVersion = ReadEmbeddedVersion();
        public const string DefaultGitHubRepo = "holli-tools/gemini-quota-monitor";

        private static string ReadEmbeddedVersion() {
            try {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(VersionFileName)) {
                    if (stream != null) {
                        using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                            string line = reader.ReadLine();
                            if (!string.IsNullOrWhiteSpace(line)) {
                                string cleaned = line.Trim();
                                if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase)) {
                                    cleaned = cleaned.Substring(1);
                                }
                                if (ConvertToComparableVersion(cleaned) != null) {
                                    return cleaned;
                                }
                            }
                        }
                    }
                }
            } catch (Exception ex) {
                Debug.WriteLine("Eingebettete VERSION konnte nicht gelesen werden: " + ex.Message);
            }
            return FallbackAppVersion;
        }
        public const string DefaultGitHubBranch = "main";
        private const int HttpTimeoutMilliseconds = 8000;
        private const int GitTimeoutMilliseconds = 10000;
        private const long MinValidExeBytes = 10240;

        public class UpdateConfig {
            public bool Enabled = true;
            public string Repository = DefaultGitHubRepo;
            public string Branch = DefaultGitHubBranch;
        }

        public class UpdateStatus {
            public bool Checked = false;
            public bool UpdateAvailable = false;
            public string LocalVersion = DefaultAppVersion;
            public string RemoteVersion = null;
            public string Source = null;
            public int CommitsAhead = 0;
            public string Reason = "";
        }

        public class UpdateApplyResult {
            public bool Success = false;
            public string NewVersion = DefaultAppVersion;
            public string Message = "";
            public bool RestartRequired = false;
        }

        private class GitCommandResult {
            public bool Success = false;
            public int ExitCode = -1;
            public string Output = "";
            public string Error = "";
        }

        private class TimeoutWebClient : WebClient {
            private readonly int timeoutMs;

            public TimeoutWebClient(int timeoutMs) {
                this.timeoutMs = timeoutMs;
                Encoding = Encoding.UTF8;
            }

            protected override WebRequest GetWebRequest(Uri address) {
                WebRequest request = base.GetWebRequest(address);
                if (request != null) {
                    request.Timeout = timeoutMs;
                    request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                    var httpReq = request as HttpWebRequest;
                    if (httpReq != null) {
                        httpReq.ReadWriteTimeout = timeoutMs;
                    }
                }
                return request;
            }
        }

        public static string GetAppDirectory() {
            try {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                return Path.GetDirectoryName(exePath);
            } catch {
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public static string GetSafeChildPath(string baseDirectory, string relativePath) {
            if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(relativePath)) {
                throw new ArgumentException("Basisverzeichnis und relativer Pfad dürfen nicht leer sein.");
            }
            string resolvedBase = Path.GetFullPath(baseDirectory);
            if (!resolvedBase.EndsWith(Path.DirectorySeparatorChar.ToString())) {
                resolvedBase += Path.DirectorySeparatorChar;
            }
            string combinedPath = Path.GetFullPath(Path.Combine(resolvedBase, relativePath));
            if (!combinedPath.StartsWith(resolvedBase, StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException("Sicherheitsverletzung: Ungültiger Dateipfad '" + relativePath + "'.");
            }
            return combinedPath;
        }

        public static bool IsSafeGitIdentifier(string identifier) {
            if (string.IsNullOrWhiteSpace(identifier)) return false;
            if (identifier.Contains("..")) return false;
            return Regex.IsMatch(identifier, @"^[a-zA-Z0-9][a-zA-Z0-9._/-]*$");
        }

        public static Version ConvertToComparableVersion(string rawVersion) {
            if (string.IsNullOrWhiteSpace(rawVersion)) return null;
            string cleaned = rawVersion.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase)) {
                cleaned = cleaned.Substring(1);
            }
            if (Regex.IsMatch(cleaned, @"^\d+$")) {
                cleaned = cleaned + ".0";
            }
            if (!Regex.IsMatch(cleaned, @"^\d+(\.\d+){1,3}$")) {
                return null;
            }

            string[] parts = cleaned.Split('.');
            if (parts.Length == 2 && parts[1].Length <= 3) {
                // Konsistente Vergleichbarkeit für zweistellige Dezimal-Versionen (z. B. 0.3 -> 0.300, 0.31 -> 0.310, 1.0 -> 1.000)
                parts[1] = parts[1].PadRight(3, '0');
                cleaned = string.Join(".", parts);
            }

            Version parsed;
            if (Version.TryParse(cleaned, out parsed)) {
                return parsed;
            }
            return null;
        }

        public static string FormatVersionText(string rawVersion) {
            if (string.IsNullOrWhiteSpace(rawVersion)) return DefaultAppVersion;
            string cleaned = rawVersion.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase)) {
                cleaned = cleaned.Substring(1);
            }
            if (ConvertToComparableVersion(cleaned) == null) {
                return DefaultAppVersion;
            }
            return cleaned;
        }

        public static string GetLocalAppVersion(string baseDirectory) {
            try {
                if (string.IsNullOrWhiteSpace(baseDirectory)) {
                    baseDirectory = GetAppDirectory();
                }
                string versionPath = GetSafeChildPath(baseDirectory, VersionFileName);
                if (File.Exists(versionPath)) {
                    string[] lines = File.ReadAllLines(versionPath, Encoding.UTF8);
                    if (lines != null && lines.Length > 0 && !string.IsNullOrWhiteSpace(lines[0])) {
                        return FormatVersionText(lines[0]);
                    }
                }
            } catch { }
            return DefaultAppVersion;
        }

        public static UpdateConfig LoadUpdateConfig(string baseDirectory) {
            var cfg = new UpdateConfig();
            if (string.IsNullOrWhiteSpace(baseDirectory)) {
                baseDirectory = GetAppDirectory();
            }

            string computerName = Environment.MachineName;
            if (string.IsNullOrWhiteSpace(computerName)) {
                computerName = "UNKNOWN";
            } else {
                computerName = computerName.Trim();
            }

            string[] candidates = new string[] {
                "update_config.local.json",
                "update_config." + computerName + ".json",
                "update_config.json"
            };

            string selectedPath = null;
            for (int i = 0; i < candidates.Length; i++) {
                try {
                    string p = GetSafeChildPath(baseDirectory, candidates[i]);
                    if (File.Exists(p)) {
                        selectedPath = p;
                        break;
                    }
                } catch { }
            }

            if (selectedPath == null) {
                return cfg;
            }

            try {
                string rawJson = File.ReadAllText(selectedPath, Encoding.UTF8);
                var serializer = new JavaScriptSerializer();
                var root = serializer.Deserialize<Dictionary<string, object>>(rawJson);
                if (root != null && root.ContainsKey("updateCheck") && root["updateCheck"] is Dictionary<string, object>) {
                    var uc = (Dictionary<string, object>)root["updateCheck"];
                    if (uc.ContainsKey("enabled") && uc["enabled"] != null) {
                        bool enabledVal;
                        if (bool.TryParse(uc["enabled"].ToString(), out enabledVal)) {
                            cfg.Enabled = enabledVal;
                        }
                    }
                    if (uc.ContainsKey("repository") && uc["repository"] != null) {
                        string repoVal = uc["repository"].ToString().Trim();
                        if (IsSafeGitIdentifier(repoVal) && repoVal.IndexOf('/') > 0) {
                            cfg.Repository = repoVal;
                        }
                    }
                    if (uc.ContainsKey("branch") && uc["branch"] != null) {
                        string branchVal = uc["branch"].ToString().Trim();
                        if (IsSafeGitIdentifier(branchVal)) {
                            cfg.Branch = branchVal;
                        }
                    }
                }
            } catch { }

            return cfg;
        }

        public static void CleanOldExecutable() {
            try {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                string oldPath = exePath + ".old";
                if (!File.Exists(oldPath)) return;

                for (int i = 0; i < 5; i++) {
                    try {
                        if (File.Exists(oldPath)) {
                            File.Delete(oldPath);
                        }
                        if (!File.Exists(oldPath)) break;
                    } catch {
                        Thread.Sleep(300);
                    }
                }
            } catch { }
        }

        private static string FindGitExecutable() {
            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(pathEnv)) return null;

            string[] dirs = pathEnv.Split(';');
            for (int i = 0; i < dirs.Length; i++) {
                string dir = dirs[i].Trim().Trim('"');
                if (string.IsNullOrEmpty(dir)) continue;
                try {
                    string candidate = Path.Combine(dir, "git.exe");
                    if (File.Exists(candidate)) return candidate;
                } catch { }
            }
            return null;
        }

        private static string FormatProcessArgument(string argument) {
            if (argument == null) return "\"\"";
            if (!Regex.IsMatch(argument, @"[\s""]")) return argument;
            string escaped = Regex.Replace(argument, @"(\\*)" + "\"", "$1$1\\\"");
            escaped = Regex.Replace(escaped, @"(\\+)$", "$1$1");
            return "\"" + escaped + "\"";
        }

        private static GitCommandResult InvokeGitCommand(string workingDirectory, string[] arguments, int timeoutMs = GitTimeoutMilliseconds) {
            string gitExe = FindGitExecutable();
            if (string.IsNullOrEmpty(gitExe)) {
                return new GitCommandResult { Success = false, ExitCode = -1, Error = "Git ist nicht installiert." };
            }

            var argBuilder = new StringBuilder();
            for (int i = 0; i < arguments.Length; i++) {
                if (i > 0) argBuilder.Append(" ");
                argBuilder.Append(FormatProcessArgument(arguments[i]));
            }

            var psi = new ProcessStartInfo {
                FileName = gitExe,
                Arguments = argBuilder.ToString(),
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            using (var process = new Process()) {
                process.StartInfo = psi;
                process.OutputDataReceived += (s, e) => {
                    if (e.Data != null) stdout.AppendLine(e.Data);
                };
                process.ErrorDataReceived += (s, e) => {
                    if (e.Data != null) stderr.AppendLine(e.Data);
                };

                try {
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    if (!process.WaitForExit(timeoutMs)) {
                        try { process.Kill(); } catch { }
                        return new GitCommandResult {
                            Success = false,
                            ExitCode = -1,
                            Error = "Zeitüberschreitung nach " + timeoutMs + " ms."
                        };
                    }

                    // Zweiter Aufruf ohne Timeout stellt sicher, dass alle async-Streams fertig geleert sind
                    process.WaitForExit();
                    return new GitCommandResult {
                        Success = process.ExitCode == 0,
                        ExitCode = process.ExitCode,
                        Output = stdout.ToString().Trim(),
                        Error = stderr.ToString().Trim()
                    };
                } catch (Exception ex) {
                    return new GitCommandResult {
                        Success = false,
                        ExitCode = -1,
                        Error = ex.Message
                    };
                }
            }
        }

        private static bool TrySelectHighestVersionCandidate(IEnumerable<string> candidates, out string versionText, out Version parsedVersion) {
            versionText = null;
            parsedVersion = null;
            if (candidates == null) return false;

            foreach (string candidate in candidates) {
                Version parsed = ConvertToComparableVersion(candidate);
                if (parsed != null) {
                    if (parsedVersion == null || parsed > parsedVersion) {
                        parsedVersion = parsed;
                        versionText = FormatVersionText(candidate);
                    }
                }
            }
            return parsedVersion != null;
        }

        private static UpdateStatus GetRemoteVersionFromGit(string baseDirectory, string branchName, string localVersion) {
            var status = new UpdateStatus { LocalVersion = localVersion, Source = "Git" };
            if (!IsSafeGitIdentifier(branchName)) {
                status.Reason = "Ungültiger Branch-Name '" + branchName + "'.";
                return status;
            }

            string gitDir = Path.Combine(baseDirectory, ".git");
            if (!Directory.Exists(gitDir)) {
                status.Reason = "Kein lokales Git-Repository vorhanden.";
                return status;
            }

            GitCommandResult fetchResult = InvokeGitCommand(baseDirectory, new string[] { "fetch", "origin", "--tags", "--quiet" });
            if (!fetchResult.Success) {
                status.Reason = "Git-Fetch fehlgeschlagen: " + fetchResult.Error;
                return status;
            }

            var candidates = new List<string>();
            GitCommandResult remoteVersionRes = InvokeGitCommand(baseDirectory, new string[] { "show", "origin/" + branchName + ":" + VersionFileName });
            if (remoteVersionRes.Success && !string.IsNullOrWhiteSpace(remoteVersionRes.Output)) {
                string[] lines = remoteVersionRes.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length > 0) {
                    candidates.Add(lines[0].Trim());
                }
            }

            GitCommandResult tagsRes = InvokeGitCommand(baseDirectory, new string[] { "tag", "--merged", "origin/" + branchName });
            if (tagsRes.Success && !string.IsNullOrWhiteSpace(tagsRes.Output)) {
                string[] tagLines = tagsRes.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < tagLines.Length; i++) {
                    candidates.Add(tagLines[i].Trim());
                }
            }

            int commitsAhead = 0;
            GitCommandResult revListRes = InvokeGitCommand(baseDirectory, new string[] { "rev-list", "HEAD..origin/" + branchName, "--count" });
            if (revListRes.Success && Regex.IsMatch(revListRes.Output, @"^\d+$")) {
                int.TryParse(revListRes.Output, out commitsAhead);
            }

            string highestText;
            Version highestParsed;
            TrySelectHighestVersionCandidate(candidates, out highestText, out highestParsed);

            Version localParsed = ConvertToComparableVersion(localVersion) ?? new Version(0, 0);
            bool hasNewerVersion = highestParsed != null && highestParsed > localParsed;
            bool hasNewerCommits = commitsAhead > 0 && (highestParsed == null || highestParsed >= localParsed);

            string displayRemote = !string.IsNullOrEmpty(highestText) ? highestText : localVersion;
            if (!hasNewerVersion && hasNewerCommits) {
                displayRemote = displayRemote + " (" + commitsAhead + " neue Commit(s))";
            }

            status.Checked = true;
            status.CommitsAhead = commitsAhead;
            status.RemoteVersion = displayRemote;
            status.UpdateAvailable = hasNewerVersion || hasNewerCommits;
            return status;
        }

        public static UpdateStatus GetRemoteVersionFromHttp(string repository, string branchName, string localVersion = null) {
            if (string.IsNullOrWhiteSpace(localVersion)) {
                localVersion = DefaultAppVersion;
            }
            var status = new UpdateStatus { LocalVersion = localVersion, Source = "HTTP" };
            if (!IsSafeGitIdentifier(repository) || repository.IndexOf('/') <= 0 || !IsSafeGitIdentifier(branchName)) {
                status.Reason = "Ungültige Repository- oder Branch-Angabe.";
                return status;
            }

            try {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            } catch { }

            Version localParsed = ConvertToComparableVersion(localVersion) ?? new Version(0, 0);
            string rawVersionUrl = "https://raw.githubusercontent.com/" + repository + "/" + branchName + "/" + VersionFileName;

            try {
                using (var client = new TimeoutWebClient(HttpTimeoutMilliseconds)) {
                    client.Headers.Add("User-Agent", "GeminiQuotaMonitor-Updater/" + localVersion);
                    string response = client.DownloadString(rawVersionUrl);
                    string[] lines = response.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length > 0) {
                        Version remoteParsed = ConvertToComparableVersion(lines[0]);
                        if (remoteParsed != null) {
                            status.Checked = true;
                            status.RemoteVersion = FormatVersionText(lines[0]);
                            status.UpdateAvailable = remoteParsed > localParsed;
                            return status;
                        }
                    }
                }
            } catch { }

            string tagsApiUrl = "https://api.github.com/repos/" + repository + "/tags";
            try {
                using (var client = new TimeoutWebClient(HttpTimeoutMilliseconds)) {
                    client.Headers.Add("User-Agent", "GeminiQuotaMonitor-Updater/" + localVersion);
                    string json = client.DownloadString(tagsApiUrl);
                    var serializer = new JavaScriptSerializer();
                    var tagsList = serializer.Deserialize<ArrayList>(json);
                    if (tagsList != null) {
                        var tagNames = new List<string>();
                        foreach (object item in tagsList) {
                            var tagObj = item as Dictionary<string, object>;
                            if (tagObj != null && tagObj.ContainsKey("name") && tagObj["name"] != null) {
                                tagNames.Add(tagObj["name"].ToString());
                            }
                        }

                        string highestText;
                        Version highestParsed;
                        if (TrySelectHighestVersionCandidate(tagNames, out highestText, out highestParsed)) {
                            status.Checked = true;
                            status.RemoteVersion = highestText;
                            status.UpdateAvailable = highestParsed > localParsed;
                            return status;
                        }
                    }
                }
            } catch (Exception ex) {
                status.Reason = ex.Message;
                return status;
            }

            status.Reason = "Keine Versionsinformationen auf GitHub gefunden.";
            return status;
        }

        public static UpdateStatus CheckForUpdate(string baseDirectory = null, UpdateConfig config = null) {
            if (string.IsNullOrWhiteSpace(baseDirectory)) {
                baseDirectory = GetAppDirectory();
            }
            if (config == null) {
                config = LoadUpdateConfig(baseDirectory);
            }
            string localVersion = GetLocalAppVersion(baseDirectory);

            UpdateStatus gitStatus = GetRemoteVersionFromGit(baseDirectory, config.Branch, localVersion);
            if (gitStatus.Checked) {
                return gitStatus;
            }

            return GetRemoteVersionFromHttp(config.Repository, config.Branch, localVersion);
        }

        private static bool IsValidWindowsExe(string exePath) {
            try {
                var info = new FileInfo(exePath);
                if (!info.Exists || info.Length < MinValidExeBytes) return false;
                byte[] header = new byte[2];
                using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    if (fs.Read(header, 0, 2) < 2) return false;
                }
                return header[0] == 0x4D && header[1] == 0x5A; // "MZ"
            } catch {
                return false;
            }
        }

        private static UpdateApplyResult InvokeGitRepositoryUpdate(string baseDirectory, string branchName) {
            if (!IsSafeGitIdentifier(branchName)) {
                return new UpdateApplyResult { Success = false, Message = "Ungültiger Branch-Name." };
            }

            GitCommandResult statusRes = InvokeGitCommand(baseDirectory, new string[] { "status", "--porcelain", "--untracked-files=no" });
            if (!statusRes.Success) {
                return new UpdateApplyResult { Success = false, Message = "Git-Status konnte nicht geprüft werden: " + statusRes.Error };
            }

            bool stashedChanges = false;
            if (!string.IsNullOrWhiteSpace(statusRes.Output)) {
                GitCommandResult stashRes = InvokeGitCommand(baseDirectory, new string[] { "stash", "push", "-m", "Auto-Stash vor GeminiQuotaMonitor Update" });
                if (!stashRes.Success) {
                    return new UpdateApplyResult { Success = false, Message = "Lokale Änderungen konnten nicht gesichert werden: " + stashRes.Error };
                }
                stashedChanges = true;
            }

            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            string backupOldExe = currentExe + ".old";

            try {
                // Laufende EXE unter Windows durch Umbenennen entsperren, danach Kopie für git pull bereitlegen
                if (File.Exists(backupOldExe)) {
                    File.Delete(backupOldExe);
                }
                File.Move(currentExe, backupOldExe);
                File.Copy(backupOldExe, currentExe, true);
            } catch (Exception ex) {
                try {
                    if (!File.Exists(currentExe) && File.Exists(backupOldExe)) {
                        File.Move(backupOldExe, currentExe);
                    }
                } catch { }
                return new UpdateApplyResult { Success = false, Message = "Programmdatei konnte für das Update nicht vorbereitet werden: " + ex.Message };
            }

            GitCommandResult pullRes = InvokeGitCommand(baseDirectory, new string[] { "pull", "--ff-only", "origin", branchName });
            if (!pullRes.Success) {
                return new UpdateApplyResult { Success = false, Message = "Git-Pull fehlgeschlagen: " + pullRes.Error };
            }

            if (!IsValidWindowsExe(currentExe)) {
                return new UpdateApplyResult { Success = false, Message = "Aktualisierte Programmdatei ist ungültig." };
            }

            string newVer = GetLocalAppVersion(baseDirectory);
            string msg = "Update auf Version " + newVer + " erfolgreich installiert.";
            if (stashedChanges) {
                msg += " (Vorherige lokale Änderungen wurden im Git-Stash abgelegt.)";
            }
            return new UpdateApplyResult {
                Success = true,
                NewVersion = newVer,
                Message = msg,
                RestartRequired = true
            };
        }

        private static UpdateApplyResult InvokeHttpRepositoryUpdate(string baseDirectory, string repository, string branchName) {
            if (!IsSafeGitIdentifier(repository) || repository.IndexOf('/') <= 0 || !IsSafeGitIdentifier(branchName)) {
                return new UpdateApplyResult { Success = false, Message = "Ungültige Repository- oder Branch-Angabe." };
            }

            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            string backupOldExe = currentExe + ".old";
            string tempNewExe = GetSafeChildPath(baseDirectory, "GeminiQuotaMonitor.exe.new");
            string[] companionFiles = new string[] { VersionFileName, "README.md", "GeminiQuotaMonitor.cs", "update_config.json", "build.bat" };
            var stagedFiles = new List<KeyValuePair<string, string>>();

            try {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                string localVersion = GetLocalAppVersion(baseDirectory);

                using (var client = new TimeoutWebClient(HttpTimeoutMilliseconds)) {
                    client.Headers.Add("User-Agent", "GeminiQuotaMonitor-Updater/" + localVersion);

                    string exeUrl = "https://raw.githubusercontent.com/" + repository + "/" + branchName + "/GeminiQuotaMonitor.exe";
                    client.DownloadFile(exeUrl, tempNewExe);

                    if (!IsValidWindowsExe(tempNewExe)) {
                        throw new InvalidOperationException("Heruntergeladene Programmdatei ist unvollständig oder beschädigt.");
                    }

                    for (int i = 0; i < companionFiles.Length; i++) {
                        string relPath = companionFiles[i];
                        string targetPath = GetSafeChildPath(baseDirectory, relPath);
                        string stagedPath = targetPath + ".new";
                        string fileUrl = "https://raw.githubusercontent.com/" + repository + "/" + branchName + "/" + relPath;
                        client.DownloadFile(fileUrl, stagedPath);
                        stagedFiles.Add(new KeyValuePair<string, string>(stagedPath, targetPath));
                    }
                }

                if (File.Exists(backupOldExe)) {
                    File.Delete(backupOldExe);
                }

                File.Move(currentExe, backupOldExe);
                File.Move(tempNewExe, currentExe);

                for (int i = 0; i < stagedFiles.Count; i++) {
                    string staged = stagedFiles[i].Key;
                    string target = stagedFiles[i].Value;
                    if (File.Exists(target)) {
                        File.Delete(target);
                    }
                    File.Move(staged, target);
                }

                string newVer = GetLocalAppVersion(baseDirectory);
                return new UpdateApplyResult {
                    Success = true,
                    NewVersion = newVer,
                    Message = "Update auf Version " + newVer + " erfolgreich heruntergeladen.",
                    RestartRequired = true
                };
            } catch (Exception ex) {
                try {
                    if (File.Exists(tempNewExe)) File.Delete(tempNewExe);
                    for (int i = 0; i < stagedFiles.Count; i++) {
                        if (File.Exists(stagedFiles[i].Key)) File.Delete(stagedFiles[i].Key);
                    }
                    if (!File.Exists(currentExe) && File.Exists(backupOldExe)) {
                        File.Move(backupOldExe, currentExe);
                    }
                } catch { }
                return new UpdateApplyResult {
                    Success = false,
                    Message = "Download der Update-Dateien fehlgeschlagen: " + ex.Message
                };
            }
        }

        public static UpdateApplyResult ApplyUpdate(UpdateStatus status, UpdateConfig config = null, string baseDirectory = null) {
            if (string.IsNullOrWhiteSpace(baseDirectory)) {
                baseDirectory = GetAppDirectory();
            }
            if (config == null) {
                config = LoadUpdateConfig(baseDirectory);
            }

            if (status != null && status.Source == "Git") {
                return InvokeGitRepositoryUpdate(baseDirectory, config.Branch);
            }
            return InvokeHttpRepositoryUpdate(baseDirectory, config.Repository, config.Branch);
        }

        public static void RestartApplication(string baseDirectory = null) {
            if (string.IsNullOrWhiteSpace(baseDirectory)) {
                baseDirectory = GetAppDirectory();
            }
            string exePath = GetSafeChildPath(baseDirectory, "GeminiQuotaMonitor.exe");
            Program.ReleaseSingleInstanceMutex();

            var psi = new ProcessStartInfo {
                FileName = exePath,
                WorkingDirectory = baseDirectory,
                UseShellExecute = false
            };
            Process.Start(psi);
        }
    }
}
