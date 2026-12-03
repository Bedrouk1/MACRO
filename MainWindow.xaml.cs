using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using BedroukMacroController.Services;

namespace BedroukMacroController;

public partial class MainWindow : Window
{
    private const string AppTitle = "BEDROUK Macro Studio";

    private const int HotkeyClickId = 9001;
    private const int HotkeyHoldId = 9002;
    private const int HotkeyEmergencyId = 9003;
    private const int HotkeyFarmId = 9004;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    private readonly AppDataService _data;
    private AppSettings _settings;
    private List<MacroProfile> _profiles;
    private readonly Stopwatch _sessionClock = Stopwatch.StartNew();
    private readonly DispatcherTimer _uiTimer;
    private volatile bool _clickPaused;
    private string _activeProfileName = "Default";

    private CancellationTokenSource? _clickCts;
    private CancellationTokenSource? _farmCts;
    private long _clickCount;
    private int _activationCount;
    private int _farmSweepCount;
    private Key _holdKey = Key.W;
    private Key _farmForwardKey = Key.W;
    private Key _farmLeftKey = Key.A;
    private Key _farmRightKey = Key.D;
    private HwndSource? _source;
    private IntPtr _hwnd;
    private readonly List<int> _registeredHotkeys = new();
    private bool _shutDown;
    private readonly Queue<string> _recentLogs = new();

    private static readonly Brush Idle = Freeze("#566084");
    private static readonly Brush Green = Freeze("#34D399");
    private static readonly Brush Yellow = Freeze("#FBBF24");
    private static readonly Brush Purple = Freeze("#A78BFA");

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public MainWindow()
    {
        _data = new AppDataService();
        _settings = _data.LoadSettings();
        _profiles = _data.LoadProfiles();

        InitializeComponent();
        MacroProfile? active = _profiles.FirstOrDefault(p => p.Name.Equals(_settings.ActiveProfileName, StringComparison.OrdinalIgnoreCase));
        active ??= _profiles.FirstOrDefault();
        if (active is not null)
        {
            _activeProfileName = active.Name;
            _settings.ActiveProfileName = active.Name;
            ApplyProfileValues(active);
            if (!active.Name.Equals(_data.LoadSettings().ActiveProfileName, StringComparison.OrdinalIgnoreCase))
                _data.SaveSettings(_settings);
        }

        KeyBox.Text = KeyName(_holdKey);
        ApplySettings(_settings, reRegisterHotkeys: false);
        UpdateStats();
        UpdateRecentActivity();
        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => Root.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer.Tick += (_, _) => UpdateRuntime();
        _uiTimer.Start();
        Closing += (_, _) => Shutdown();
        Closed += (_, _) => Shutdown();
    }

    // ------------------------------------------------------------------ window plumbing

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        RegisterConfiguredHotkeys();

        try
        {
            int on = 1;
            DwmSetWindowAttribute(_hwnd, 20, ref on, sizeof(int));
            int caption = 0x001B1310;
            DwmSetWindowAttribute(_hwnd, 35, ref caption, sizeof(int));
            int text = 0x00F5ECE9;
            DwmSetWindowAttribute(_hwnd, 36, ref text, sizeof(int));
        }
        catch { /* cosmetic only */ }
    }

    private void RegisterConfiguredHotkeys()
    {
        foreach (int id in _registeredHotkeys) UnregisterHotKey(_hwnd, id);
        _registeredHotkeys.Clear();

        TryRegister(HotkeyClickId, _settings.ClickHotkey, "Auto Clicker");
        TryRegister(HotkeyHoldId, _settings.HoldHotkey, "Hold Key");
        TryRegister(HotkeyEmergencyId, _settings.EmergencyHotkey, "Emergency Stop");
        TryRegister(HotkeyFarmId, _settings.FarmHotkey, "Farming Mode");

        RefreshHotkeyLabels();
    }

    private void TryRegister(int id, string keyName, string label)
    {
        if (!Enum.TryParse(keyName, ignoreCase: true, out Key key)) return;
        int virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0 || virtualKey > 0xFE) return;
        if (RegisterHotKey(_hwnd, id, MOD_NOREPEAT, (uint)virtualKey))
            _registeredHotkeys.Add(id);
        else
            Log($"{label} shortcut {keyName} is unavailable (Windows error {Marshal.GetLastWin32Error()}). Use the on-screen controls.", "Warning");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case HotkeyClickId:
                    if (_clickCts == null) StartClick(); else StopClick(_settings.ClickHotkey);
                    break;
                case HotkeyHoldId:
                    if (InputEngine.AnyKeyHeld && _farmCts == null) ReleaseHeldKey();
                    else if (_farmCts == null && _clickCts == null) HoldKey();
                    break;
                case HotkeyEmergencyId:
                    EmergencyStop(_settings.EmergencyHotkey);
                    break;
                case HotkeyFarmId:
                    if (_farmCts == null) StartFarm(); else StopFarm(_settings.FarmHotkey);
                    break;
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;
        _clickCts?.Cancel();
        _farmCts?.Cancel();
        _clickCts = null;
        _farmCts = null;
        InputEngine.ReleaseAll();
        if (InputEngine.AnythingHeld)
            _data.AppendActivity($"Shutdown could not confirm release of every tracked input (Win32 error {InputEngine.LastInputError}).", "Error");

        _uiTimer.Stop();
        foreach (int id in _registeredHotkeys) UnregisterHotKey(_hwnd, id);
        _registeredHotkeys.Clear();
        _source?.RemoveHook(WndProc);
    }

    // ------------------------------------------------------------------ auto clicker

    private void StartClick_Click(object sender, RoutedEventArgs e) => StartClick();
    private void StopClick_Click(object sender, RoutedEventArgs e) => StopClick("button");

    private async void StartClick()
    {
        if (_clickCts != null) return;
        if (_farmCts != null || InputEngine.AnythingHeld)
        {
            Warn("Stop the current macro and release its inputs before starting the clicker.");
            return;
        }

        if (!TryReadInt(IntervalBox, "Interval", 10, 3_600_000, out int interval)) return;
        if (!TryReadInt(DurationBox, "Click duration", 1, 5000, out int duration)) return;
        if (duration >= interval)
        {
            Warn("Click duration must be shorter than the interval.");
            DurationBox.Focus();
            return;
        }
        if (!TryReadInt(DelayBox, "Start delay", 0, 60, out int delaySec)) return;
        if (!TryReadInt(MaxClicksBox, "Max clicks", 0, 1_000_000, out int maxClicks)) return;

        ClickButton button = RbRight.IsChecked == true ? ClickButton.Right
                           : RbMiddle.IsChecked == true ? ClickButton.Middle
                           : ClickButton.Left;

        var cts = new CancellationTokenSource();
        _clickCts = cts;
        _clickPaused = false;
        _clickCount = 0;
        ClickCounter.Text = $"{Tr("Clicks")}: 0";
        ClickRateText.Text = $"{Tr("Average")}: 0.0 CPS";
        ClickElapsedText.Text = " · 00:00";
        _activationCount++;
        UpdateStats();
        SetClickUi(running: true, "Preparing...");
        Log($"Auto clicker queued · {button} · interval {interval} ms · duration {duration} ms.");

        var progress = new Progress<ClickProgress>(p =>
        {
            ClickCounter.Text = $"{Tr("Clicks")}: {p.Count:N0}";
            ClickRateText.Text = $"{Tr("Average")}: {p.Cps:N1} CPS";
            ClickElapsedText.Text = " · " + FormatDuration(p.Elapsed);
            if (!string.IsNullOrWhiteSpace(p.Status)) ClickStatus.Text = p.Status;
        });

        try
        {
            await Task.Run(() => RunClickLoopAsync(button, interval, duration, delaySec, maxClicks, progress, cts.Token), cts.Token);
            if (maxClicks > 0 && _clickCount >= maxClicks)
                Log($"Auto clicker completed · {_clickCount:N0} clicks.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            InputEngine.ReleaseAll();
            Log("Auto clicker error: " + ex.Message, "Error");
            Warn("The clicker stopped because an input operation failed.\n\n" + ex.Message);
        }
        finally
        {
            if (!InputEngine.MouseUp(button))
                Log($"Final mouse release could not be confirmed (error {InputEngine.LastInputError}).", "Error");
            if (ReferenceEquals(_clickCts, cts))
            {
                _clickCts = null;
                _clickPaused = false;
                SetClickUi(running: false, "Stopped");
                UpdateGlobalStatus();
            }
            cts.Dispose();
        }
    }

    private async Task RunClickLoopAsync(ClickButton button, int intervalMs, int durationMs, int delaySeconds,
        int maxClicks, IProgress<ClickProgress> progress, CancellationToken token)
    {
        using var timerResolution = new TimerResolutionScope();
        for (int seconds = delaySeconds; seconds > 0; seconds--)
        {
            progress.Report(new ClickProgress(0, 0, TimeSpan.Zero, $"{Tr("Starting in")} {seconds}s · {Tr("switch to your target window")}"));
            await Task.Delay(1000, token).ConfigureAwait(false);
        }

        var clock = Stopwatch.StartNew();
        long startTimestamp = Stopwatch.GetTimestamp();
        long intervalTicks = Math.Max(1, (long)(intervalMs * (double)Stopwatch.Frequency / 1000d));
        long lastUiUpdate = 0;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            while (_clickPaused)
            {
                progress.Report(new ClickProgress(_clickCount, _clickCount / Math.Max(0.001, clock.Elapsed.TotalSeconds), clock.Elapsed, Tr("Paused · press Resume to continue")));
                await Task.Delay(60, token).ConfigureAwait(false);
            }

            if (!InputEngine.MouseDown(button))
            {
                int error = InputEngine.LastInputError;
                string details = error == 0 ? "No extended Win32 error was reported." : new Win32Exception(error).Message;
                throw new InvalidOperationException($"Windows rejected SendInput (error {error}: {details}). Check application privileges and whether input is blocked by the target application.");
            }

            try
            {
                await WaitForTimestampAsync(Stopwatch.GetTimestamp() + (long)(durationMs * (double)Stopwatch.Frequency / 1000d), token)
                    .ConfigureAwait(false);
            }
            finally
            {
                if (!InputEngine.MouseUp(button))
                    throw new InvalidOperationException($"Windows did not confirm mouse release (error {InputEngine.LastInputError}).");
            }

            _clickCount++;
            double cps = _clickCount / Math.Max(0.001, clock.Elapsed.TotalSeconds);
            long elapsedMs = (long)clock.Elapsed.TotalMilliseconds;
            if (elapsedMs - lastUiUpdate >= 100 || (maxClicks > 0 && _clickCount >= maxClicks))
            {
                string runStatus = Tr("Running · " + button + " click");
                progress.Report(new ClickProgress(_clickCount, cps, clock.Elapsed, runStatus));
                lastUiUpdate = elapsedMs;
            }

            if (maxClicks > 0 && _clickCount >= maxClicks) break;

            long nextDeadline = startTimestamp + ((long)_clickCount * intervalTicks);
            long now = Stopwatch.GetTimestamp();
            if (nextDeadline <= now)
            {
                // Skip missed slots rather than sending a burst of catch-up clicks.
                long elapsedTicks = Math.Max(0, now - startTimestamp);
                long nextSlot = (elapsedTicks / intervalTicks) + 1;
                nextDeadline = startTimestamp + (nextSlot * intervalTicks);
            }
            await WaitForTimestampAsync(nextDeadline, token).ConfigureAwait(false);
        }
    }

    private static async Task WaitForTimestampAsync(long deadlineTimestamp, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            long remainingTicks = deadlineTimestamp - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0) return;

            double remainingMs = remainingTicks * 1000d / Stopwatch.Frequency;
            if (remainingMs > 1.25)
            {
                int delayMs = Math.Max(1, (int)Math.Floor(remainingMs - 0.75));
                await Task.Delay(delayMs, token).ConfigureAwait(false);
            }
            else
            {
                // Only the final sub-millisecond window is busy-waited, and it runs
                // on the worker thread rather than blocking the WPF dispatcher.
                var spinner = new SpinWait();
                while (Stopwatch.GetTimestamp() < deadlineTimestamp)
                {
                    token.ThrowIfCancellationRequested();
                    spinner.SpinOnce();
                }
                return;
            }
        }
    }

    private sealed record ClickProgress(long Count, double Cps, TimeSpan Elapsed, string Status);

    private void PauseClick_Click(object sender, RoutedEventArgs e)
    {
        if (_clickCts is null) return;
        _clickPaused = !_clickPaused;
        PauseClickBtn.Content = Tr(_clickPaused ? "▶  Resume" : "Ⅱ  Pause");
        ClickStatus.Text = Tr(_clickPaused ? "Pausing after the current click..." : "Resuming...");
        Log(_clickPaused ? "Auto clicker paused." : "Auto clicker resumed.");
    }

    private void StopClick(string source)
    {
        var cts = _clickCts;
        if (cts == null || cts.IsCancellationRequested) return;
        cts.Cancel();
        InputEngine.ReleaseAll();
        StartClickBtn.IsEnabled = false;
        StopClickBtn.IsEnabled = false;
        PauseClickBtn.IsEnabled = false;
        ClickStatus.Text = Tr("Stopping · releasing mouse");
        Log($"Auto clicker stopping ({source}).");
    }

    private void SetClickUi(bool running, string status)
    {
        StartClickBtn.IsEnabled = !running;
        StopClickBtn.IsEnabled = running;
        PauseClickBtn.IsEnabled = running;
        PauseClickBtn.Content = Tr(_clickPaused ? "▶  Resume" : "Ⅱ  Pause");
        IntervalBox.IsEnabled = DurationBox.IsEnabled = DelayBox.IsEnabled = MaxClicksBox.IsEnabled = !running;
        RbLeft.IsEnabled = RbRight.IsEnabled = RbMiddle.IsEnabled = !running;
        ClickStatus.Text = Tr(status);
        Pulse(ClickDot, running, Green);
        UpdateGlobalStatus();
    }

    // ------------------------------------------------------------------ hold key

    private void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = NormalizeKey(e);
        if (key == Key.Tab) return;
        e.Handled = true;
        TrySetHoldKey(key);
    }

    private void QuickKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse(tag, out Key key))
            TrySetHoldKey(key);
    }

    private bool TrySetHoldKey(Key key)
    {
        if (InputEngine.AnyKeyHeld || _farmCts != null || _clickCts != null)
        {
            Log("Stop the active macro before changing the hold key.");
            return false;
        }
        if (IsReservedOrInvalidKey(key))
        {
            Log("That key can't be used; F1–F12 are reserved for global hotkeys.");
            return false;
        }
        _holdKey = key;
        KeyBox.Text = KeyName(key);
        return true;
    }

    private void Hold_Click(object sender, RoutedEventArgs e) => HoldKey();
    private void Release_Click(object sender, RoutedEventArgs e) => ReleaseHeldKey();

    private void HoldKey()
    {
        if (_farmCts != null || _clickCts != null)
        {
            Warn("Stop the running macro before using Hold Key.");
            return;
        }
        if (InputEngine.AnyKeyHeld) return;
        int vk = KeyInterop.VirtualKeyFromKey(_holdKey);
        if (vk <= 0 || vk > 0xFE)
        {
            Warn("This key can't be sent by the program.");
            return;
        }
        if (!InputEngine.KeyDown((ushort)vk))
        {
            Warn("Windows blocked the key press. If the target app runs as administrator, run this program as administrator too.");
            return;
        }
        SetHoldUi(true);
        Log($"Holding {KeyName(_holdKey)}.");
    }

    private void ReleaseHeldKey()
    {
        if (!InputEngine.AnyKeyHeld) return;
        InputEngine.ReleaseAllKeys();
        bool stillHeld = InputEngine.AnyKeyHeld;
        SetHoldUi(stillHeld);
        if (stillHeld)
            Log($"Windows did not confirm release of every tracked key (error {InputEngine.LastInputError}).", "Error");
        else
            Log("Key released.");
    }

    private void SetHoldUi(bool holding)
    {
        HoldBtn.IsEnabled = !holding;
        ReleaseBtn.IsEnabled = holding;
        KeyBox.IsEnabled = !holding;
        HoldStatus.Text = holding ? $"{Tr("Holding")} {KeyName(_holdKey)}" : Tr("No key held");
        Pulse(HoldDot, holding, Purple);
        UpdateGlobalStatus();
    }

    // ------------------------------------------------------------------ farming mode

    private void FarmKeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = NormalizeKey(e);
        if (key == Key.Tab) return;
        e.Handled = true;
        if (sender is not TextBox box || box.Tag is not string target) return;
        TrySetFarmKey(target, key);
    }

    private bool TrySetFarmKey(string target, Key key)
    {
        if (_farmCts != null || _clickCts != null || InputEngine.AnythingHeld)
        {
            Log("Stop all active inputs before changing farming bindings.");
            return false;
        }
        if (IsReservedOrInvalidKey(key))
        {
            Log("Choose a normal movement key. Function keys F1–F12 are reserved for global shortcuts.");
            return false;
        }

        switch (target)
        {
            case "Forward": _farmForwardKey = key; FarmForwardBox.Text = KeyName(key); break;
            case "Left": _farmLeftKey = key; FarmLeftBox.Text = KeyName(key); break;
            case "Right": _farmRightKey = key; FarmRightBox.Text = KeyName(key); break;
            default: return false;
        }
        return true;
    }

    private void FarmStart_Click(object sender, RoutedEventArgs e) => StartFarm();
    private void FarmStop_Click(object sender, RoutedEventArgs e) => StopFarm("button");

    private async void StartFarm()
    {
        if (_farmCts != null) return;
        if (_clickCts != null || InputEngine.AnythingHeld)
        {
            Warn("Stop the other macro and release its inputs before starting Farming Mode.");
            return;
        }

        if (!TryReadInt(FarmSweepBox, "Sweep time", 40, 3000, out int sweepMs)) return;
        if (!TryReadInt(FarmDelayBox, "Start delay", 0, 60, out int delaySec)) return;

        int forwardVk = KeyInterop.VirtualKeyFromKey(_farmForwardKey);
        int leftVk = KeyInterop.VirtualKeyFromKey(_farmLeftKey);
        int rightVk = KeyInterop.VirtualKeyFromKey(_farmRightKey);
        if (forwardVk <= 0 || leftVk <= 0 || rightVk <= 0 || forwardVk == leftVk || forwardVk == rightVk || leftVk == rightVk)
        {
            Warn("Forward, left and right bindings must be three different valid keys.");
            return;
        }

        bool sideSweep = FarmSideSweepCheck.IsChecked == true;
        var cts = new CancellationTokenSource();
        _farmCts = cts;
        var ct = cts.Token;
        _activationCount++;
        _farmSweepCount = 0;
        FarmCounter.Text = "";
        UpdateStats();
        SetFarmUi(true, "Preparing...");

        try
        {
            using var timerResolution = new TimerResolutionScope();
            for (int s = delaySec; s > 0; s--)
            {
                FarmStatus.Text = $"{Tr("Starting in")} {s}s · {Tr("switch to your target window")}";
                FarmStepText.Text = Tr("Switch to the game window");
                await Task.Delay(1000, ct);
            }

            if (!InputEngine.MouseDown(ClickButton.Left))
            {
                Warn("Windows blocked the mouse input. Try running both apps at the same privilege level.");
                return;
            }
            if (!InputEngine.KeyDown((ushort)forwardVk))
            {
                InputEngine.ReleaseAll();
                Warn("Windows blocked the forward key input.");
                return;
            }

            FarmStatus.Text = Tr(sideSweep ? "Running · gentle side sweep" : "Running · straight forward");
            FarmStepText.Text = sideSweep
                ? $"{Tr("FORWARD +")} {KeyName(_farmLeftKey)}"
                : $"{Tr("FORWARD +")} {Tr("LMB")}";
            Log($"Farming Mode started · forward {KeyName(_farmForwardKey)} · mine LMB" +
                (sideSweep ? $" · alternate {KeyName(_farmLeftKey)}/{KeyName(_farmRightKey)} every {sweepMs} ms." : "."));

            while (!ct.IsCancellationRequested)
            {
                if (!sideSweep)
                {
                    await Task.Delay(250, ct);
                    continue;
                }

                if (!InputEngine.KeyDown((ushort)leftVk))
                {
                    Warn("Could not send the left-sweep key.");
                    break;
                }
                FarmStepText.Text = $"{Tr("FORWARD +")} {KeyName(_farmLeftKey)}";
                await Task.Delay(sweepMs, ct);
                if (!InputEngine.KeyUp((ushort)leftVk))
                {
                    Log($"Could not release the left-sweep key (error {InputEngine.LastInputError}).", "Error");
                    break;
                }

                if (!InputEngine.KeyDown((ushort)rightVk))
                {
                    Warn("Could not send the right-sweep key.");
                    break;
                }
                FarmStepText.Text = $"{Tr("FORWARD +")} {KeyName(_farmRightKey)}";
                await Task.Delay(sweepMs, ct);
                if (!InputEngine.KeyUp((ushort)rightVk))
                {
                    Log($"Could not release the right-sweep key (error {InputEngine.LastInputError}).", "Error");
                    break;
                }

                _farmSweepCount++;
                FarmCounter.Text = $"{Tr("Sweeps")}: {_farmSweepCount:N0}";
                UpdateStats();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log("Farming Mode error: " + ex.Message);
        }
        finally
        {
            InputEngine.ReleaseAll();
            if (ReferenceEquals(_farmCts, cts))
            {
                _farmCts = null;
                SetFarmUi(false, "Inactive · ready");
                FarmStepText.Text = Tr("Waiting for start");
            }
            cts.Dispose();
        }
    }

    private void StopFarm(string source)
    {
        var cts = _farmCts;
        if (cts == null || cts.IsCancellationRequested) return;
        cts.Cancel();
        InputEngine.ReleaseAll();
        FarmStartBtn.IsEnabled = false;
        FarmStopBtn.IsEnabled = false;
        FarmStatus.Text = Tr("Stopping · releasing all inputs");
        FarmStepText.Text = Tr("Stopping safely");
        Log($"Farming Mode stopping ({source}).");
    }

    private void SetFarmUi(bool running, string status)
    {
        FarmStartBtn.IsEnabled = !running;
        FarmStopBtn.IsEnabled = running;
        FarmForwardBox.IsEnabled = FarmLeftBox.IsEnabled = FarmRightBox.IsEnabled = !running;
        FarmSweepBox.IsEnabled = FarmDelayBox.IsEnabled = FarmSideSweepCheck.IsEnabled = !running;
        FarmStatus.Text = Tr(status);
        Pulse(FarmDot, running, Green);
        UpdateGlobalStatus();
    }

    // ------------------------------------------------------------------ emergency stop

    private void Emergency_Click(object sender, RoutedEventArgs e) => EmergencyStop("button");

    private void EmergencyStop(string source)
    {
        bool clickWasRunning = _clickCts != null;
        bool farmWasRunning = _farmCts != null;
        _clickCts?.Cancel();
        _farmCts?.Cancel();
        _clickPaused = false;

        InputEngine.ReleaseAll();
        bool inputsStillTracked = InputEngine.AnythingHeld;
        if (clickWasRunning)
        {
            StartClickBtn.IsEnabled = false;
            StopClickBtn.IsEnabled = false;
            PauseClickBtn.IsEnabled = false;
            PauseClickBtn.Content = Tr("Ⅱ  Pause");
            ClickStatus.Text = Tr("Emergency stop · releasing");
        }
        else SetClickUi(running: false, "Stopped");

        if (farmWasRunning)
        {
            FarmStartBtn.IsEnabled = false;
            FarmStopBtn.IsEnabled = false;
            FarmStatus.Text = Tr("Emergency stop · releasing");
            FarmStepText.Text = Tr("Stopped safely");
        }
        else SetFarmUi(running: false, "Stopped · all inputs released");

        SetHoldUi(InputEngine.AnyKeyHeld);
        if (inputsStillTracked)
            Log($"EMERGENCY STOP ({source}) - Windows did not confirm release of all tracked inputs (error {InputEngine.LastInputError}).", "Error");
        else
            Log($"EMERGENCY STOP ({source}) - all tracked inputs released.", "Info");
    }

    // ------------------------------------------------------------------ dashboard helpers

    private void UpdateGlobalStatus()
    {
        bool active = _clickCts != null || _farmCts != null || InputEngine.AnythingHeld;
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        StatusText.Text = LocalizationService.Translate(active ? "ACTIVE" : "INACTIVE", isPersian);
        StatusText.Foreground = active ? (Brush)new SolidColorBrush(Color.FromRgb(251, 191, 36)) : (Brush)new SolidColorBrush(Color.FromRgb(249, 168, 212));
        StatusDot.Fill = active ? Yellow : Green;
        EngineText.Text = LocalizationService.Translate(active ? "RUNNING" : "READY", isPersian);
        EngineText.Foreground = active ? Yellow : Green;
        if (StatusDot.Effect is System.Windows.Media.Effects.DropShadowEffect glow)
            glow.Color = active ? (Color)ColorConverter.ConvertFromString("#FBBF24") : (Color)ColorConverter.ConvertFromString("#34D399");
        Pulse(StatusDot, active, null);
    }

    private void UpdateStats()
    {
        ActivationCountText.Text = _activationCount.ToString("N0", CultureInfo.InvariantCulture);
        FarmSweepCountText.Text = _farmSweepCount.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static void Pulse(Ellipse dot, bool on, Brush? onBrush)
    {
        if (onBrush != null) dot.Fill = on ? onBrush : Idle;
        if (on)
        {
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.25, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase()
            });
        }
        else
        {
            dot.BeginAnimation(OpacityProperty, null);
            dot.Opacity = 1.0;
        }
    }

    private static Key NormalizeKey(KeyEventArgs e)
    {
        Key key = e.Key;
        if (key == Key.System) key = e.SystemKey;
        if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
        if (key == Key.DeadCharProcessed) key = e.DeadCharProcessedKey;
        return key;
    }

    private bool IsReservedOrInvalidKey(Key key)
        => key is Key.None or Key.LWin or Key.RWin or Key.Sleep
           or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
           || key is >= Key.F1 and <= Key.F12;

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private bool TryReadInt(TextBox box, string name, int min, int max, out int value)
    {
        string text = NormalizeDigits(box.Text.Trim());
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value < min || value > max)
        {
            Warn($"{name} must be a whole number between {min:N0} and {max:N0}.");
            box.Focus();
            box.SelectAll();
            return false;
        }
        return true;
    }

    private static string NormalizeDigits(string s)
        => new(s.Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c).ToArray());

    private string Tr(string text) => LocalizationService.Translate(text,
        _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase));

    private void Warn(string message)
        => MessageBox.Show(this, message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Log(string message, string category = "Info")
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _recentLogs.Enqueue(line);
        while (_recentLogs.Count > 20) _recentLogs.Dequeue();
        LogText.Text = line;
        LogText.ToolTip = string.Join(Environment.NewLine, _recentLogs);
        _data.AppendActivity(message, category);
        UpdateRecentActivity();
    }

    private void UpdateRecentActivity()
    {
        var entries = _data.ReadActivity(4);
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        DashboardRecentActivityText.Text = entries.Count == 0
            ? LocalizationService.Translate("No activity recorded yet.", isPersian)
            : string.Join(Environment.NewLine, entries.Select(entry =>
            {
                string message = entry.Message.Replace('\r', ' ').Replace('\n', ' ');
                if (message.Length > 105) message = message[..102] + "...";
                return $"{entry.Timestamp.LocalDateTime:HH:mm}  ·  {entry.Category.ToUpperInvariant()}  ·  {message}";
            }));
    }

    private void NavOverview_Click(object sender, RoutedEventArgs e) => ModulesScroll.ScrollToTop();
    private void NavClicker_Click(object sender, RoutedEventArgs e) => ClickerCard.BringIntoView();
    private void NavHold_Click(object sender, RoutedEventArgs e) => HoldCard.BringIntoView();
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenWorkspace(0);
    private void Profiles_Click(object sender, RoutedEventArgs e) => OpenWorkspace(1);
    private void Activity_Click(object sender, RoutedEventArgs e) => OpenWorkspace(2);
    private void Help_Click(object sender, RoutedEventArgs e) => OpenWorkspace(3);
    private void About_Click(object sender, RoutedEventArgs e) => OpenWorkspace(4);

    private void OpenWorkspace(int tabIndex)
    {
        var window = new ManagementWindow(
            _data,
            _settings,
            GetCurrentProfile,
            settings => ApplySettings(settings, reRegisterHotkeys: true),
            ApplyProfile,
            () => _clickCts is null && _farmCts is null && !InputEngine.AnythingHeld,
            this);
        window.SelectTab(tabIndex);
        window.ShowDialog();
        _settings = _data.LoadSettings();
        _profiles = _data.LoadProfiles();
        UpdateRecentActivity();
        MacroProfile? active = _profiles.FirstOrDefault(p => p.Name.Equals(_settings.ActiveProfileName, StringComparison.OrdinalIgnoreCase));
        if (active is not null) _activeProfileName = active.Name;
    }

    private void LogText_Click(object sender, MouseButtonEventArgs e) => OpenWorkspace(2);

    private MacroProfile GetCurrentProfile()
    {
        int Read(TextBox box, int fallback) => int.TryParse(NormalizeDigits(box.Text.Trim()), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        return new MacroProfile
        {
            Name = _activeProfileName,
            ClickIntervalMs = Read(IntervalBox, 1000),
            ClickDurationMs = Read(DurationBox, 50),
            ClickStartDelaySeconds = Read(DelayBox, 2),
            ClickMaxCount = Read(MaxClicksBox, 0),
            MouseButton = RbRight.IsChecked == true ? "Right" : RbMiddle.IsChecked == true ? "Middle" : "Left",
            HoldKey = _holdKey.ToString(),
            FarmForwardKey = _farmForwardKey.ToString(),
            FarmLeftKey = _farmLeftKey.ToString(),
            FarmRightKey = _farmRightKey.ToString(),
            FarmSweepMs = Read(FarmSweepBox, 180),
            FarmStartDelaySeconds = Read(FarmDelayBox, 3),
            FarmSideSweep = FarmSideSweepCheck.IsChecked == true
        };
    }

    private void ApplyProfile(MacroProfile profile)
    {
        if (_clickCts is not null || _farmCts is not null || InputEngine.AnythingHeld)
        {
            Warn("Stop all macros before switching profiles.");
            return;
        }
        ApplyProfileValues(profile);
        _activeProfileName = profile.Name;
        _settings.ActiveProfileName = profile.Name;
        Log($"Profile '{profile.Name}' applied.");
    }

    private void ApplyProfileValues(MacroProfile profile)
    {
        IntervalBox.Text = profile.ClickIntervalMs.ToString(CultureInfo.InvariantCulture);
        DurationBox.Text = profile.ClickDurationMs.ToString(CultureInfo.InvariantCulture);
        DelayBox.Text = profile.ClickStartDelaySeconds.ToString(CultureInfo.InvariantCulture);
        MaxClicksBox.Text = profile.ClickMaxCount.ToString(CultureInfo.InvariantCulture);
        RbRight.IsChecked = profile.MouseButton == "Right";
        RbMiddle.IsChecked = profile.MouseButton == "Middle";
        RbLeft.IsChecked = profile.MouseButton is not ("Right" or "Middle");
        if (Enum.TryParse(profile.HoldKey, true, out Key holdKey) && !IsReservedOrInvalidKey(holdKey)) _holdKey = holdKey;
        if (Enum.TryParse(profile.FarmForwardKey, true, out Key forwardKey) && !IsReservedOrInvalidKey(forwardKey)) _farmForwardKey = forwardKey;
        if (Enum.TryParse(profile.FarmLeftKey, true, out Key leftKey) && !IsReservedOrInvalidKey(leftKey)) _farmLeftKey = leftKey;
        if (Enum.TryParse(profile.FarmRightKey, true, out Key rightKey) && !IsReservedOrInvalidKey(rightKey)) _farmRightKey = rightKey;
        FarmSweepBox.Text = profile.FarmSweepMs.ToString(CultureInfo.InvariantCulture);
        FarmDelayBox.Text = profile.FarmStartDelaySeconds.ToString(CultureInfo.InvariantCulture);
        FarmSideSweepCheck.IsChecked = profile.FarmSideSweep;
        KeyBox.Text = KeyName(_holdKey);
        FarmForwardBox.Text = KeyName(_farmForwardKey);
        FarmLeftBox.Text = KeyName(_farmLeftKey);
        FarmRightBox.Text = KeyName(_farmRightKey);
    }

    private void ApplySettings(AppSettings settings, bool reRegisterHotkeys)
    {
        _settings = settings;
        bool isPersian = settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        LocalizationService.Apply(this, isPersian);
        ApplyTheme(settings.Theme, settings.Accent);
        RefreshHotkeyLabels();
        UpdateGlobalStatus();
        if (reRegisterHotkeys && _hwnd != IntPtr.Zero) RegisterConfiguredHotkeys();
    }

    private void RefreshHotkeyLabels()
    {
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        ClickHotkeyBadgeText.Text = _settings.ClickHotkey;
        ClickHotkeyQuickBadgeText.Text = _settings.ClickHotkey;
        HoldHotkeyBadgeText.Text = _settings.HoldHotkey;
        HoldHotkeyQuickBadgeText.Text = _settings.HoldHotkey;
        FarmHotkeyBadgeText.Text = _settings.FarmHotkey;
        FarmHotkeyModuleBadgeText.Text = isPersian ? $"تغییر حالت {_settings.FarmHotkey}" : $"{_settings.FarmHotkey} TOGGLE";
        EmergencyBtn.Content = isPersian
            ? $"■  توقف اضطراری — رهاسازی همه ورودی‌ها  ({_settings.EmergencyHotkey})"
            : $"■  EMERGENCY STOP — RELEASE ALL INPUTS  ({_settings.EmergencyHotkey})";
        HotkeyFooterText.Text = isPersian
            ? $"{_settings.ClickHotkey} کلیک  ·  {_settings.HoldHotkey} نگه‌دار  ·  {_settings.EmergencyHotkey} توقف  ·  {_settings.FarmHotkey} فارم"
            : $"{_settings.ClickHotkey} CLICKER   ·   {_settings.HoldHotkey} HOLD   ·   {_settings.EmergencyHotkey} STOP   ·   {_settings.FarmHotkey} FARM";
    }

    private void ApplyTheme(string theme, string accent)
    {
        string primary = accent switch
        {
            "Cyan" => "#22D3EE",
            "Emerald" => "#34D399",
            "Rose" => "#FB7185",
            _ => "#A78BFA"
        };
        string secondary = accent switch
        {
            "Cyan" => "#3B82F6",
            "Emerald" => "#10B981",
            "Rose" => "#C084FC",
            _ => "#7C3AED"
        };
        SetSolidBrush("PurpleBrush", primary);
        SetGradientBrush("PrimaryBrush", primary, secondary);
        SetGradientBrush("RainbowBrush", primary, secondary);
        SetGradientBrush("CoolBrush", primary, "#34D399");

        bool obsidian = theme.Equals("Obsidian", StringComparison.OrdinalIgnoreCase);
        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(obsidian ? "#07080B" : "#080A14"));
        SetSolidBrush("PanelBrush", obsidian ? "#111319" : "#161B2A");
        SetSolidBrush("PanelBorderBrush", obsidian ? "#282D3B" : "#2A3250");
        SetSolidBrush("InputBrush", obsidian ? "#090B10" : "#0F1320");
    }

    private static void SetSolidBrush(string key, string hex)
    {
        if (Application.Current.Resources[key] is SolidColorBrush brush)
            brush.Color = (Color)ColorConverter.ConvertFromString(hex);
    }

    private static void SetGradientBrush(string key, string start, string end)
    {
        if (Application.Current.Resources[key] is LinearGradientBrush gradient && gradient.GradientStops.Count >= 2)
        {
            gradient.GradientStops[0].Color = (Color)ColorConverter.ConvertFromString(start);
            gradient.GradientStops[1].Color = (Color)ColorConverter.ConvertFromString(end);
        }
    }

    private void UpdateRuntime()
    {
        TimeSpan elapsed = _sessionClock.Elapsed;
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        RuntimeText.Text = LocalizationService.Translate("Session", isPersian) + " " + FormatDuration(elapsed);
    }

    private static string FormatDuration(TimeSpan elapsed)
        => $"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";

    private static Brush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(CultureInfo.InvariantCulture),
        Key.LeftShift => "Left Shift",
        Key.RightShift => "Right Shift",
        Key.LeftCtrl => "Left Ctrl",
        Key.RightCtrl => "Right Ctrl",
        Key.LeftAlt => "Left Alt",
        Key.RightAlt => "Right Alt",
        Key.Return => "Enter",
        Key.Back => "Backspace",
        Key.Prior => "Page Up",
        Key.Next => "Page Down",
        _ => Regex.Replace(key.ToString(), "(?<=[a-z0-9])(?=[A-Z])", " ")
    };
}
