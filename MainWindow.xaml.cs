using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using WinRT.Interop;
using Microsoft.UI;
using System.Windows.Input;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace PowerControl
{
    public sealed partial class MainWindow : Window
    {
        public ObservableCollection<PowerPlan> PowerPlans { get; set; } = new();

        public ICommand ShowWindowCommand { get; }
        public ICommand EfficiencyCommand { get; }
        public ICommand BalancedCommand { get; }
        public ICommand PerformanceCommand { get; }
        public ICommand OpenSettingsCommand { get; }
        public ICommand ExitCommand { get; }

        private bool _isUpdatingUI = false;
        private AppWindow _appWindow;

        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

        public MainWindow()
        {
            this.InitializeComponent();

            this.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            IntPtr hWnd = WindowNative.GetWindowHandle(this);
            WindowId wndId = Win32Interop.GetWindowIdFromWindow(hWnd);
            _appWindow = AppWindow.GetFromWindowId(wndId);
            _appWindow.Closing += AppWindow_Closing;

            // Open the window at a smaller size
            _appWindow.Resize(new Windows.Graphics.SizeInt32 { Width = 450, Height = 650 });

            ShowWindowCommand = new RelayCommand(() => _appWindow.Show());
            EfficiencyCommand = new RelayCommand(() => { SetOverlayNatively(0); LoadCurrentOverlay(); });
            BalancedCommand = new RelayCommand(() => { SetOverlayNatively(1); LoadCurrentOverlay(); });
            PerformanceCommand = new RelayCommand(() => { SetOverlayNatively(2); LoadCurrentOverlay(); });
            OpenSettingsCommand = new RelayCommand(() => _appWindow.Show());
            ExitCommand = new RelayCommand(() => { TrayIcon.Dispose(); Application.Current.Exit(); });

            LoadPowerPlans();
            LoadCurrentOverlay();
            CheckStartupState();
        }

        private void CheckStartupState()
        {
            try
            {
                // Open the classic Windows run key in read-only mode
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false);
                if (key != null)
                {
                    // If our specific value exists, the toggle should be checked!
                    object? value = key.GetValue("PowerControl");
                    StartupToggle.IsChecked = value != null;
                }
            }
            catch { /* Silently fail if registry access is blocked */ }
        }

        private void StartupToggle_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Open the classic Windows run key in writable mode
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                if (key != null)
                {
                    if (StartupToggle.IsChecked == true)
                    {
                        // Get the exact path where this .exe is currently running from
                        string? exePath = Environment.ProcessPath;

                        // Wrap it in quotes so Windows doesn't trip over folders with spaces in their names
                        key.SetValue("PowerControl", $"\"{exePath}\"");
                    }
                    else
                    {
                        // Remove the key to disable startup
                        key.DeleteValue("PowerControl", false);
                    }
                }
            }
            catch { /* Silently fail if registry access is blocked */ }
        }

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            args.Cancel = true;
            sender.Hide();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
        }

        private void LoadPowerPlans()
        {
            _isUpdatingUI = true;
            PowerPlans.Clear();
            TrayLegacyPlansMenu.Items.Clear();

            var plans = PowerManagerHelper.GetPowerPlans();
            foreach (var plan in plans)
            {
                PowerPlans.Add(plan);

                Guid currentPlanId = plan.Id;

                var menuItem = new ToggleMenuFlyoutItem
                {
                    Text = plan.Name,
                    IsChecked = plan.IsActive
                };

                menuItem.Command = new RelayCommand(() =>
                {
                    PowerManagerHelper.SetActivePowerPlan(currentPlanId);
                    LoadPowerPlans(); // Refresh the UI and checkmarks
                });

                TrayLegacyPlansMenu.Items.Add(menuItem);
            }

            PowerPlanList.ItemsSource = PowerPlans;
            PowerPlanList.SelectedItem = PowerPlans.FirstOrDefault(p => p.IsActive);
            _isUpdatingUI = false;
        }

        private void LoadCurrentOverlay()
        {
            if (PowerManagerHelper.GetSystemPowerStatus(out var status))
            {
                bool isCurrentlyAc = status.ACLineStatus == 1;

                AcModeComboBox.IsEnabled = isCurrentlyAc;
                DcModeComboBox.IsEnabled = !isCurrentlyAc;

                if (PowerManagerHelper.PowerGetEffectiveOverlayScheme(out Guid activeOverlay) == 0)
                {
                    int index = 1;
                    if (activeOverlay == PowerManagerHelper.OverlayBetterBattery) index = 0;
                    if (activeOverlay == PowerManagerHelper.OverlayBetterPerformance) index = 2;

                    _isUpdatingUI = true;
                    if (isCurrentlyAc)
                        AcModeComboBox.SelectedIndex = index;
                    else
                        DcModeComboBox.SelectedIndex = index;
                    _isUpdatingUI = false;
                }
            }
        }

        private void AcModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            ApplyOverlayIfMatchingState(true, AcModeComboBox.SelectedIndex);
        }

        private void DcModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            ApplyOverlayIfMatchingState(false, DcModeComboBox.SelectedIndex);
        }

        private void ApplyOverlayIfMatchingState(bool isAcDropdown, int selectedIndex)
        {
            if (PowerManagerHelper.GetSystemPowerStatus(out var status))
            {
                bool isCurrentlyAc = status.ACLineStatus == 1;

                if (isAcDropdown == isCurrentlyAc)
                {
                    SetOverlayNatively(selectedIndex);
                }
            }
        }

        private void SetOverlayNatively(int modeIndex)
        {
            Guid overlayGuid = modeIndex switch
            {
                0 => PowerManagerHelper.OverlayBetterBattery,
                2 => PowerManagerHelper.OverlayBetterPerformance,
                _ => PowerManagerHelper.OverlayBalanced
            };

            PowerManagerHelper.PowerSetActiveOverlayScheme(ref overlayGuid);
        }

        private void PowerPlanList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;

            if (PowerPlanList.SelectedItem is PowerPlan selectedPlan)
            {
                PowerManagerHelper.SetActivePowerPlan(selectedPlan.Id);
                LoadPowerPlans();
            }
        }

        private void AlwaysOnTopButton_Click(object sender, RoutedEventArgs e)
        {
            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsAlwaysOnTop = AlwaysOnTopButton.IsChecked ?? false;
            }
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        public RelayCommand(Action execute) => _execute = execute;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _execute();
    }
}