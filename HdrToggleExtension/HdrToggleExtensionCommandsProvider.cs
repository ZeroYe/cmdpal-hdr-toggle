using System.Text;
using HdrToggleExtension.Commands;
using HdrToggleExtension.Helpers;
using HdrToggleExtension.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace HdrToggleExtension;

public sealed partial class HdrToggleExtensionCommandsProvider : CommandProvider
{
    private readonly SettingsManager _settingsManager;
    private readonly HdrMonitorsPage _monitorsPage;
    private readonly DisplayChangeWatcher _displayChangeWatcher;
    private readonly object _syncLock = new();

    private readonly CommandItem _toggleItem;
    private readonly CommandItem _manageItem;
    private readonly CommandItem _enableItem;
    private readonly CommandItem _disableItem;

    private readonly CommandContextItem _openListContext;
    private readonly CommandContextItem _enableAllContext;
    private readonly CommandContextItem _disableAllContext;
    private readonly CommandContextItem _refreshContext;
    private readonly CommandContextItem _settingsContext;

    private CancellationTokenSource? _recheckCts;
    private string _lastStateSignature = string.Empty;
    private bool _lastShowDedicated;
    private bool _disposed;

    public HdrToggleExtensionCommandsProvider()
    {
        Id = "ZeroYe.HdrToggleExtension";
        DisplayName = "屏幕 HDR 开关";
        Icon = IconHelpers.FromRelativePath("Assets\\AppIcon.png");

        // Critical: disable Command Palette's static top-level freezing so live HDR status updates immediately.
        Frozen = false;

        _settingsManager = new SettingsManager();
        _monitorsPage = new HdrMonitorsPage(_settingsManager, OnHdrActionTriggered, SyncTopLevelIfChanged);
        Settings = _settingsManager.Settings;

        _openListContext = new CommandContextItem(_monitorsPage)
        {
            Title = "打开多屏 HDR 列表",
            Subtitle = "查看并单独控制每块显示器",
        };

        _enableAllContext = new CommandContextItem(
            new SetBatchHdrCommand(enable: true, allDisplays: true, _settingsManager, OnHdrActionTriggered))
        {
            Title = "开启所有支持 HDR 的显示器 (Enable All)",
        };

        _disableAllContext = new CommandContextItem(
            new SetBatchHdrCommand(enable: false, allDisplays: true, _settingsManager, OnHdrActionTriggered))
        {
            Title = "关闭所有显示器的 HDR (Disable All)",
        };

        _refreshContext = new CommandContextItem(
            new RefreshHdrStatusCommand(_settingsManager, OnManualRefresh))
        {
            Title = "刷新 HDR 状态 (Refresh)",
        };

        _settingsContext = new CommandContextItem(_settingsManager.Settings.SettingsPage)
        {
            Title = "扩展设置 (Settings)",
        };

        _toggleItem = new CommandItem(new ToggleTargetHdrCommand(_settingsManager, OnHdrActionTriggered))
        {
            Title = "切换屏幕 HDR (Toggle HDR)",
            MoreCommands = [_openListContext, _enableAllContext, _disableAllContext, _refreshContext, _settingsContext],
        };

        _manageItem = new CommandItem(_monitorsPage)
        {
            Title = "管理屏幕 HDR (HDR Displays)",
            Icon = IconHelpers.FromRelativePath("Assets\\AppIcon.png"),
            MoreCommands = [_enableAllContext, _disableAllContext, _refreshContext, _settingsContext],
        };

        _enableItem = new CommandItem(
            new SetBatchHdrCommand(enable: true, allDisplays: false, _settingsManager, OnHdrActionTriggered))
        {
            Title = "开启屏幕 HDR (Enable HDR)",
            Icon = IconHelpers.FromRelativePath("Assets\\HdrOn.png"),
            MoreCommands = [_enableAllContext, _openListContext, _settingsContext],
        };

        _disableItem = new CommandItem(
            new SetBatchHdrCommand(enable: false, allDisplays: false, _settingsManager, OnHdrActionTriggered))
        {
            Title = "关闭屏幕 HDR (Disable HDR)",
            Icon = IconHelpers.FromRelativePath("Assets\\HdrOff.png"),
            MoreCommands = [_disableAllContext, _openListContext, _settingsContext],
        };

        _lastShowDedicated = _settingsManager.ShowDedicatedOnOffCommands;
        ApplyDisplayState(DisplayHdrService.GetDisplays(), forceUpdate: true, raiseProviderChanged: false);

        _settingsManager.SettingsUpdated += (_, _) =>
        {
            SyncState(forceUpdate: true, refreshMonitorsPage: true);
        };

        _displayChangeWatcher = new DisplayChangeWatcher(
            onDisplayChanged: ScheduleDelayedRecheck,
            onCommandPaletteScreenMayHaveChanged: OnCommandPaletteScreenMoved);
    }

    public override ICommandItem[] TopLevelCommands()
    {
        // Always sync with current Windows display state whenever CmdPal asks for top-level commands.
        var displays = DisplayHdrService.GetDisplays();
        ApplyDisplayState(displays, forceUpdate: false, raiseProviderChanged: false);

        return _settingsManager.ShowDedicatedOnOffCommands
            ? [_toggleItem, _manageItem, _enableItem, _disableItem]
            : [_toggleItem, _manageItem];
    }

    public override ICommandItem? GetCommandItem(string id)
    {
        return id switch
        {
            HdrCommandIds.Toggle => _toggleItem,
            HdrCommandIds.MonitorsPage => _manageItem,
            HdrCommandIds.Enable => _enableItem,
            HdrCommandIds.Disable => _disableItem,
            HdrCommandIds.EnableAll => _enableAllContext,
            HdrCommandIds.DisableAll => _disableAllContext,
            HdrCommandIds.Refresh => _refreshContext,
            _ => base.GetCommandItem(id),
        };
    }

    public override ICommand? GetCommand(string id)
    {
        return GetCommandItem(id)?.Command ?? base.GetCommand(id);
    }

    public override void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            lock (_syncLock)
            {
                _recheckCts?.Cancel();
                _recheckCts?.Dispose();
                _recheckCts = null;
            }

            _displayChangeWatcher.Dispose();
        }

        base.Dispose();
    }

    private void OnHdrActionTriggered()
    {
        // Immediately sync once, then re-verify after Windows finishes async DWM HDR transition.
        SyncState(forceUpdate: true, refreshMonitorsPage: true);
        ScheduleDelayedRecheck();
    }

    private void OnManualRefresh()
    {
        SyncState(forceUpdate: true, refreshMonitorsPage: true);
    }

    private void OnCommandPaletteScreenMoved()
    {
        if (_disposed)
        {
            return;
        }

        SyncState(forceUpdate: false, refreshMonitorsPage: true);

        // Command Palette may activate first and reposition onto the target monitor ~50-100ms later.
        _ = Task.Run(async () =>
        {
            await Task.Delay(120).ConfigureAwait(false);
            if (!_disposed)
            {
                SyncState(forceUpdate: false, refreshMonitorsPage: true);
            }
        });
    }

    private void SyncTopLevelIfChanged(IReadOnlyList<DisplayHdrInfo> displays)
    {
        ApplyDisplayState(displays, forceUpdate: false, raiseProviderChanged: true);
    }

    private void ScheduleDelayedRecheck()
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken token;
        lock (_syncLock)
        {
            _recheckCts?.Cancel();
            _recheckCts?.Dispose();
            _recheckCts = new CancellationTokenSource();
            token = _recheckCts.Token;
        }

        _ = Task.Run(
            async () =>
            {
                int[] delaysMs = [250, 700, 1500];
                foreach (var delay in delaysMs)
                {
                    try
                    {
                        await Task.Delay(delay, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    if (_disposed || token.IsCancellationRequested)
                    {
                        return;
                    }

                    SyncState(forceUpdate: false, refreshMonitorsPage: true);
                }
            },
            token);
    }

    private void SyncState(bool forceUpdate, bool refreshMonitorsPage)
    {
        if (_disposed)
        {
            return;
        }

        var displays = DisplayHdrService.GetDisplays();
        var changed = ApplyDisplayState(displays, forceUpdate, raiseProviderChanged: true);
        if (refreshMonitorsPage && (forceUpdate || changed))
        {
            _monitorsPage.Refresh();
        }
    }

    private bool ApplyDisplayState(
        IReadOnlyList<DisplayHdrInfo> displays,
        bool forceUpdate,
        bool raiseProviderChanged)
    {
        lock (_syncLock)
        {
            _settingsManager.RefreshDisplayChoices(displays);

            var showDedicated = _settingsManager.ShowDedicatedOnOffCommands;
            var resolution = DisplayHdrService.ResolveTargets(displays, _settingsManager.DefaultTarget);
            var signature = BuildStateSignature(
                displays,
                _settingsManager.DefaultTarget,
                showDedicated,
                resolution.CurrentPaletteDisplay?.StableKey);
            var structureChanged = showDedicated != _lastShowDedicated;
            var stateChanged = !string.Equals(signature, _lastStateSignature, StringComparison.Ordinal);

            if (!forceUpdate && !stateChanged && !structureChanged)
            {
                return false;
            }

            _lastStateSignature = signature;
            _lastShowDedicated = showDedicated;

            var hdrCapable = displays.Where(d => d.IsHdrSupported).ToList();
            var enabledDisplays = hdrCapable.Where(d => d.IsHdrEnabled).ToList();
            var targets = resolution.Targets;
            var targetLabel = resolution.ScopeLabel;
            var anyTargetEnabled = targets.Any(d => d.IsHdrEnabled);
            var isCurrentMode = string.Equals(_settingsManager.DefaultTarget, TargetSelectionModes.Current, StringComparison.OrdinalIgnoreCase);

            var summarySubtitle = hdrCapable.Count == 0
                ? "HDR Displays · 未检测到支持 HDR 的显示器"
                : enabledDisplays.Count == 0
                    ? $"HDR Displays · 0/{hdrCapable.Count} 台已开启 · 查看并分别控制各显示器"
                    : $"HDR Displays · {enabledDisplays.Count}/{hdrCapable.Count} 台已开启 ({string.Join("、", enabledDisplays.Select(d => d.DisplayLabel))})";

            string toggleSubtitle;
            string toggleIconPath;
            if (resolution.CurrentDisplayUnsupported && resolution.CurrentPaletteDisplay is not null)
            {
                toggleSubtitle = $"Toggle HDR · 当前屏幕 {resolution.CurrentPaletteDisplay.DisplayLabel} 不支持 HDR";
                toggleIconPath = "Assets\\HdrUnsupported.png";
            }
            else if (targets.Count == 0)
            {
                toggleSubtitle = "Toggle HDR · 未检测到支持 HDR 的显示器";
                toggleIconPath = "Assets\\HdrUnsupported.png";
            }
            else if (targets.Count == 1)
            {
                var prefix = isCurrentMode ? "当前屏幕 " : string.Empty;
                toggleSubtitle = anyTargetEnabled
                    ? $"Toggle HDR · {prefix}{targets[0].DisplayLabel} 已开启 → 点击关闭 HDR"
                    : $"Toggle HDR · {prefix}{targets[0].DisplayLabel} 已关闭 → 点击开启 HDR";
                toggleIconPath = anyTargetEnabled ? "Assets\\HdrOn.png" : "Assets\\HdrOff.png";
            }
            else
            {
                toggleSubtitle = anyTargetEnabled
                    ? $"Toggle HDR · {targetLabel}（{targets.Count(d => d.IsHdrEnabled)}/{targets.Count} 台已开启）→ 点击全部关闭"
                    : $"Toggle HDR · {targetLabel}（当前均已关闭）→ 点击全部开启";
                toggleIconPath = anyTargetEnabled ? "Assets\\HdrOn.png" : "Assets\\HdrOff.png";
            }

            // Mutate persistent CommandItem properties in place to emit INotifyPropChanged to CmdPal UI.
            _settingsContext.Subtitle = $"默认目标：{targetLabel}";

            _toggleItem.Subtitle = toggleSubtitle;
            _toggleItem.Icon = IconHelpers.FromRelativePath(toggleIconPath);

            _manageItem.Subtitle = summarySubtitle;
            _enableItem.Subtitle = $"Turn On HDR · 开启 {targetLabel} 的 HDR";
            _disableItem.Subtitle = $"Turn Off HDR · 关闭 {targetLabel} 的 HDR";

            if (raiseProviderChanged)
            {
                RaiseItemsChanged();
            }

            return true;
        }
    }

    private static string BuildStateSignature(
        IReadOnlyList<DisplayHdrInfo> displays,
        string defaultTarget,
        bool showDedicated,
        string? currentPaletteDisplayKey)
    {
        var sb = new StringBuilder(160);
        sb.Append(defaultTarget)
            .Append('|').Append(showDedicated ? '1' : '0')
            .Append('|').Append(currentPaletteDisplayKey ?? string.Empty);
        foreach (var d in displays)
        {
            sb.Append('|')
                .Append(d.StableKey).Append(':')
                .Append(d.IsPrimary ? 'P' : 'S')
                .Append(d.IsHdrSupported ? '1' : '0')
                .Append(d.IsHdrEnabled ? '1' : '0')
                .Append((int)d.ActiveColorMode);
        }

        return sb.ToString();
    }
}
