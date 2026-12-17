using Avalonia.Controls;
using VolumetricSelection2077.App.Services;
using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Interactivity;
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;
using VolumetricSelection2077.App.Enums;
using VolumetricSelection2077.App.Extensions;
using VolumetricSelection2077.App.Models;
using VolumetricSelection2077.App.ViewModels;
using VolumetricSelection2077.App.ViewStructures;
using VolumetricSelection2077.Core.Components;
using VolumetricSelection2077.Core.Enums;
using VolumetricSelection2077.Core.Services;
using WolvenKit.Common;

namespace VolumetricSelection2077.App.Views;
public partial class MainWindow : Window
{
    private const string FindSelectionProgressSection = "find-selection-progress";
    
    private readonly ProcessDispatcher _processService;
    private readonly MainWindowViewModel _mainWindowViewModel;
    private readonly ProgressBar _progressBar;
    private readonly TrackedDispatchTimer _dispatcherTimer;
    private readonly AppProgressService _progressService;
    
    public TextBlock ProgressTextBlock { get; }
    
    public MainWindow()
    {
        InitializeComponent();
        
        var sp = App.AppHost!.Services;
        
        _processService = sp.GetRequiredService<ProcessDispatcher>();
        _progressService = (sp.GetRequiredService<IProgressService>() as AppProgressService)!;
        
        DataContext = new MainWindowViewModel();
        _mainWindowViewModel = (DataContext as MainWindowViewModel)!;
        
        try
        {
            InitializeLogger();
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }
        
        var result = sp.GetRequiredService<ICacheService>().InitializationResult;
        var message = string.IsNullOrWhiteSpace(result.Message)
            ? "Cache initialization completed."
            : $"Cache initialization: {result.Message}";

        switch (result.Status)
        {
            case ResultStatus.Error:
                Logger.Error(message);
                break;
            case ResultStatus.Warning:
                Logger.Warning(message);
                break;
            case ResultStatus.Ok:
            default:
                Logger.Info(message);
                break;
        }
                
        
        Closed += OnMainWindowClosed;
        
        var progressBar = this.FindControl<ProgressBar>("ProgressBar");
        var progressTextBlock = this.FindControl<TextBlock>("TimerTextBlock");
        if (progressTextBlock == null || progressBar == null)
        {
            var error =
                $"Could not find one or more ui components: ProgressBar: {_progressBar}, TimerTextBlock: {ProgressTextBlock}";
            Logger.Error(error);
            throw new InvalidOperationException(error);
        }
        ProgressTextBlock = progressTextBlock;
        _progressBar = progressBar;
        
        _dispatcherTimer = new TrackedDispatchTimer() { Interval = TimeSpan.FromSeconds(1) };
        _dispatcherTimer.Tick += (_, _) => ProgressTextBlock.Text = $"{Utils.FormatElapsedTimeMMSS(_dispatcherTimer.Elapsed)}";
        _progressService.OnProgressChangedOnUiThread += (_, _) => _progressBar.Value = _progressService.Progress * 10;
    }
    
    /// <summary>
    /// Initializes the Logger Service and UI Sink
    /// </summary>
    /// <exception cref="InvalidOperationException">Could not find the log viewer in the UI</exception>
    /// <exception cref="ArgumentException">Log Directory its build is invalid</exception>
    /// <exception cref="IOException"></exception>
    private void InitializeLogger()
    {
        Directory.CreateDirectory(_mainWindowViewModel.Settings.LogDirectory);

        var logViewer = this.FindControl<LogViewer>("LogViewer");
        if (logViewer == null)
        {
            throw new InvalidOperationException("LogViewer control not found");
        }

        Logger.Initialize(_mainWindowViewModel.Settings.LogDirectory);
        Logger.AddSink(new LogViewerSink(logViewer, "[{Timestamp:yyyy-MM-dd HH:mm:ss}] {Message:lj}{NewLine}{Exception}"));
    }
    
    private async void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_mainWindowViewModel.IsProcessing) return;
        _mainWindowViewModel.SettingsOpen = true;
        var settingsWindow = new SettingsWindow();
        await settingsWindow.ShowDialog(this);
        _mainWindowViewModel.SettingsOpen = false;
    }

    private async void FindSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_mainWindowViewModel.IsProcessing) return;
        
        _dispatcherTimer.Start();
        var processProgress = new ProgressService();
        processProgress.OnProgressChanged += ReportProcessProgress;
        try
        {
            _mainWindowViewModel.MainTaskProcessing = true;
            AddQueuedFilters();
            
            _progressService.Clear();
            _progressService.AddSection(new ProgressSection(FindSelectionProgressSection, 1)
            {
                Current = 0,
                Target = 1000
            });
            
            var result = await Task.Run(() => _processService.StartProcess(null, processProgress));
            switch (result.Status)
            {
                case ResultStatus.Error:
                    Logger.Error($"Failed to query world data with error: {result.Message}");
                    break;
                case ResultStatus.Warning:
                    Logger.Warning($"Encountered warning while querying world data: {result.Message}");
                    break;
                case ResultStatus.Ok when result.Message != "":
                    Logger.Info(result.Message);
                    break;
                case ResultStatus.Ok:
                default:
                    break;
                    
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Critical error: {ex}");
        }
        finally
        {
            _progressService.CompleteAll();
            processProgress.OnProgressChanged -= ReportProcessProgress;
            _dispatcherTimer.Stop();
            var formattedTime = Utils.FormatElapsedTime(_dispatcherTimer.Elapsed);
            Logger.Info($"Process finished after: {formattedTime}");
            _mainWindowViewModel.MainTaskProcessing = false;
        }

        return;

        void ReportProcessProgress(object? progressSender, EventArgs args)
        {
            _progressService.SetProgress(FindSelectionProgressSection, (uint)(processProgress.Progress * 10));
        }
    }
    
    private void ResourceFilterTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox textBox)
            return;
        var text = textBox.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            return;
        textBox.Text = string.Empty;
        _mainWindowViewModel.Settings.Data.ResourceNameFilter.Add(text.ToLower());
        _mainWindowViewModel.Settings.SaveSettings();
    }
    
    private void RemoveResourceNameFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: string item })
        {
            Dispatcher.UIThread.Post(() =>
            {
                _mainWindowViewModel.Settings.Data.ResourceNameFilter.Remove(item.ToLower());
                _mainWindowViewModel.Settings.SaveSettings();
            });
        }
    }
    private void ResourceFilterTextBox_GotFocus(object? sender, GotFocusEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            FlyoutBase.ShowAttachedFlyout(textBox);
        }
    }
    
    private void DebugNameFilterTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox textBox)
            return;
        var text = textBox.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            return;
        textBox.Text = string.Empty;
        _mainWindowViewModel.Settings.Data.DebugNameFilter.Add(text.ToLower());
        _mainWindowViewModel.Settings.SaveSettings();
    }
    
    private void RemoveDebugNameFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: string item })
            return;
        _mainWindowViewModel.Settings.Data.DebugNameFilter.Remove(item.ToLower());
        _mainWindowViewModel.Settings.SaveSettings();
    }
    private void DebugNameFilterTextBox_GotFocus(object? sender, GotFocusEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            FlyoutBase.ShowAttachedFlyout(textBox);
        }
    }

    private void SwitchFilterModeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button)
            return;
        _mainWindowViewModel.Settings.Data.FilterModeOr = !_mainWindowViewModel.Settings.Data.FilterModeOr;
        _mainWindowViewModel.Settings.SaveSettings();
        _mainWindowViewModel.FilterModeOr = _mainWindowViewModel.Settings.Data.FilterModeOr;
    }

    private void ToggleFilterVisibility_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button)
            return;
        _mainWindowViewModel.IsFilterSelectionVisible = !_mainWindowViewModel.IsFilterSelectionVisible;
        AddQueuedFilters();
    }
    
    public void ToggleParameterVisibility_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button)
        {
            _mainWindowViewModel.IsParameterSelectionVisible = !_mainWindowViewModel.IsParameterSelectionVisible;
        }
    }
    
    private void SelectAllClick(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _mainWindowViewModel.FilteredNodeTypeFilterItems)
        {
            _mainWindowViewModel.Settings.Data.NodeTypeFilter.Add(item.Label);
            item.IsChecked = true;
        }

        RefreshItems();
    }

    private void DeselectAllClick(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _mainWindowViewModel.FilteredNodeTypeFilterItems)
        {
            _mainWindowViewModel.Settings.Data.NodeTypeFilter.Remove(item.Label);
            item.IsChecked = false;
        }

        RefreshItems();
    }

    private void RefreshItems()
    {
        foreach (var item in _mainWindowViewModel.FilteredNodeTypeFilterItems)
        {
            item.NotifyChange(_mainWindowViewModel.Settings.Data.NodeTypeFilter);
        }
        
        foreach (var item in _mainWindowViewModel.NodeTypeFilterItems)
        {
            item.NotifyChange(_mainWindowViewModel.Settings.Data.NodeTypeFilter);
        }
    }
    
    private void Label_Click(object sender, PointerPressedEventArgs e)
    {
        var label = sender as Label;

        if (label?.DataContext is NodeTypeFilterItem item)
        {
            item.IsChecked = !item.IsChecked;
        }
    }
    
    /// <summary>
    /// Shows the debug window while making sure only one exists at a time
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void DebugWindowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_mainWindowViewModel.DebugWindowInstance != null) return;
        _mainWindowViewModel.DebugWindowInstance = new DebugWindow(this);
        _mainWindowViewModel.DebugWindowInstance.Closed += (_, _) =>
        {
            _mainWindowViewModel.DebugWindowInstance = null;
            _mainWindowViewModel.DebugWindowInstanceChanged();
        };
        _mainWindowViewModel.DebugWindowInstance.Show();
        _mainWindowViewModel.DebugWindowInstanceChanged();
    }
    
    /// <summary>
    /// Adds Filters that are currently in the text box but not yet committed
    /// </summary>
    public void AddQueuedFilters()
    {
        if (!string.IsNullOrEmpty(ResourceFilterTextBox.Text?.Trim()))
        {
            _mainWindowViewModel.Settings.Data.ResourceNameFilter.Add(ResourceFilterTextBox.Text.ToLower());
            ResourceFilterTextBox.Text = string.Empty;
        }
        if (!string.IsNullOrEmpty(DebugNameFilterTextBox.Text?.Trim()))
        {
            _mainWindowViewModel.Settings.Data.DebugNameFilter.Add(DebugNameFilterTextBox.Text.ToLower());
            DebugNameFilterTextBox.Text = string.Empty;
        }
        _mainWindowViewModel.Settings.SaveSettings();
    }
    
     /// <summary>
    /// Updates saved window position
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void MainWindow_PositionChanged(object? sender, PixelPointEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var newPos = e.Point;
            if (WindowState != WindowState.Normal)
                return;
            _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosX = newPos.X;
            _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosY = newPos.Y;
        });
    }

    private bool _wasMaximized;
    /// <summary>
    /// Updates saved window size and sets the correct size after returning from maximized state
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var newSize = e.NewSize;
            if (WindowState == WindowState.Maximized)
                _wasMaximized = true;
            if (WindowState == WindowState.Normal)
            {
                if (_wasMaximized)
                {
                    try
                    {
                        Width = _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosWidth / DesktopScaling;
                        Height = _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosHeight / DesktopScaling;
                    }
                    catch (Exception ex)
                    {
                        Logger.Exception(ex, "Failed to set window size after returning from maximized state");
                    }
                    _wasMaximized = false;
                }
                else
                {
                    _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosWidth = (int)(newSize.Width * DesktopScaling);
                    _mainWindowViewModel.Settings.Data.WindowRecoveryState.PosHeight = (int)(newSize.Height * DesktopScaling);
                }

            }
        });
    }
    /// <summary>
    /// Sets the position, size and state of the window safely
    /// </summary>
    /// <param name="wrs">Target state</param>
    /// <returns>true if successful</returns>
    private bool SetWindowState(WindowRecoveryState wrs)
    {
        try
        {
            Position = new PixelPoint(wrs.PosX,
                wrs.PosY);
            Width = wrs.PosWidth / DesktopScaling;
            Height = wrs.PosHeight / DesktopScaling;
            WindowState = (WindowState)wrs.WindowState;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, "Failed to set window position, size or state, using default values.");
            return false;
        }
    }
    
    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        PositionChanged += MainWindow_PositionChanged;
        SizeChanged += MainWindow_SizeChanged;

        if (!SetWindowState(_mainWindowViewModel.Settings.Data.WindowRecoveryState))
        {
            _mainWindowViewModel.Settings.Data.WindowRecoveryState = new();
            _mainWindowViewModel.Settings.SaveSettings();
            SetWindowState(_mainWindowViewModel.Settings.Data.WindowRecoveryState);
        }
        
        Logger.Info($"VS2077 Version: {_mainWindowViewModel.Settings.ProgramVersion}");
        _mainWindowViewModel.IsProcessing = true;
        
        if (ValidationService.ValidateGamePath(_mainWindowViewModel.Settings.Data.GameDirectory).Item1 ==
            GamePathValidationResult.InvalidGamePath)
        {
            Logger.Error("Failed to initialize VS2077! Invalid Game Path, update it in the settings and restart the application.");
            _mainWindowViewModel.AppInitialized = false;
            _mainWindowViewModel.IsProcessing = false;
            return;
        }
        try
        {
            var updateService = App.AppHost!.Services.GetRequiredService<UpdateService>();
            if (_mainWindowViewModel.Settings.Data.DidUpdate)
            {
                await DialogService.ShowDialog("Game Is Running",
                    "The game was running during the update, to apply changes restart the game or reload CET mods.",
                    new[]
                    {
                        new DialogButton("Ok", DialogButtonStyling.Primary)
                    }, this);
                var changelog = await updateService.GetChangelog();
                Logger.Success($"Successfully updated to {changelog.Item1}");
                Logger.Info($"Changelog:" +
                            $"\n{changelog.Item2}");
                _mainWindowViewModel.Settings.Data.GameRunningDuringUpdate = false;
                _mainWindowViewModel.Settings.Data.DidUpdate = false;
                _mainWindowViewModel.Settings.SaveSettings();
            }
            else
            {
                Logger.Info("Checking for Updates...");
                var updateExists = await updateService.CheckUpdates();
                if (updateExists.Item1)
                {
                    Logger.Warning($"Update to {updateExists.Item2} is available");
                }
                else
                {
                    Logger.Info("No updates found");
                }

                if (updateExists.Item1 && _mainWindowViewModel.Settings.Data.AutoUpdate)
                {
                    await updateService.Update();
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, "Failed to Check for Updates.");
        }

        Utils.InitializeCNames();
        
        var sw = Stopwatch.StartNew();
        
        var am = App.AppHost!.Services.GetRequiredService<IArchiveManager>();
        var ss = App.AppHost!.Services.GetRequiredService<SettingsService>();
        
        await Task.Run(() => am.Initialize(new FileInfo(ss.Data.GameExecutable)));
        
        sw.Stop();
        Logger.Info($"Initialized Archive Manager in {Utils.FormatElapsedTime(sw.Elapsed)}");
        
        _mainWindowViewModel.AppInitialized = true;
        _mainWindowViewModel.IsProcessing = false;
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        _mainWindowViewModel.Settings.Data.WindowRecoveryState.WindowState = WindowState == WindowState.Maximized ? 2 : 0;
        AddQueuedFilters();
        _mainWindowViewModel.Settings.SaveSettings();
        _mainWindowViewModel.DebugWindowInstance?.Close();
    }
}