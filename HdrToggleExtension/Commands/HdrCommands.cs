using HdrToggleExtension.Helpers;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace HdrToggleExtension.Commands;

internal static class HdrCommandIds
{
    public const string Toggle = "ZeroYe.HdrToggleExtension.Toggle";
    public const string MonitorsPage = "ZeroYe.HdrToggleExtension.MonitorsPage";
    public const string Enable = "ZeroYe.HdrToggleExtension.Enable";
    public const string Disable = "ZeroYe.HdrToggleExtension.Disable";
    public const string EnableAll = "ZeroYe.HdrToggleExtension.EnableAll";
    public const string DisableAll = "ZeroYe.HdrToggleExtension.DisableAll";
    public const string Refresh = "ZeroYe.HdrToggleExtension.Refresh";

    public static string ForDisplayToggle(string stableKey) => $"ZeroYe.HdrToggleExtension.Display.Toggle.{stableKey}";
    public static string ForDisplayEnable(string stableKey) => $"ZeroYe.HdrToggleExtension.Display.Enable.{stableKey}";
    public static string ForDisplayDisable(string stableKey) => $"ZeroYe.HdrToggleExtension.Display.Disable.{stableKey}";
    public static string ForDisplayUnsupported(string stableKey) => $"ZeroYe.HdrToggleExtension.Display.Unsupported.{stableKey}";
    public static string ForDisplaySetDefault(string stableKey) => $"ZeroYe.HdrToggleExtension.Display.SetDefault.{stableKey}";
}

internal static class HdrCommandFeedback
{
    public static CommandResult BuildResult(string message, bool showToast, bool keepOpen)
    {
        var followUp = keepOpen ? CommandResult.KeepOpen() : CommandResult.Dismiss();
        if (!showToast || string.IsNullOrWhiteSpace(message))
        {
            return followUp;
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = message,
            Result = followUp,
        });
    }

    public static string FormatBatchMessage(BatchHdrChangeResult result, bool enable, string scopeLabel)
    {
        var verb = enable ? "开启" : "关闭";
        var stateText = enable ? "开启" : "关闭";

        if (result.TargetedCount == 0)
        {
            return "未检测到支持 HDR 的活动显示器";
        }

        if (result.TargetedCount == 1 && result.Details.Count == 1)
        {
            return result.Details[0].Message;
        }

        if (result.FailedCount == 0)
        {
            if (result.ChangedCount > 0)
            {
                return $"已{verb} {result.ChangedCount} 台显示器的 HDR" +
                    (result.AlreadyInStateCount > 0 ? $"（另有 {result.AlreadyInStateCount} 台原已{stateText}）" : string.Empty);
            }

            return $"{scopeLabel}的 HDR 当前均已{stateText}";
        }

        return $"{verb} HDR 完成：成功 {result.ChangedCount} 台，失败 {result.FailedCount} 台";
    }
}

internal sealed partial class ToggleSingleMonitorHdrCommand : InvokableCommand
{
    private readonly string _stableKey;
    private readonly SettingsManager _settings;
    private readonly Action _onChanged;

    public ToggleSingleMonitorHdrCommand(
        DisplayHdrInfo display,
        SettingsManager settings,
        Action onChanged)
    {
        _stableKey = display.StableKey;
        _settings = settings;
        _onChanged = onChanged;
        Id = HdrCommandIds.ForDisplayToggle(display.StableKey);
        Name = display.IsHdrEnabled ? "关闭 HDR" : "开启 HDR";
        Icon = IconHelpers.FromRelativePath(display.IsHdrEnabled ? "Assets\\HdrOff.png" : "Assets\\HdrOn.png");
    }

    public override CommandResult Invoke()
    {
        var result = DisplayHdrService.ToggleDisplayHdr(_stableKey);
        _onChanged();
        return HdrCommandFeedback.BuildResult(result.Message, _settings.ShowToast, keepOpen: true);
    }
}

internal sealed partial class SetSingleMonitorHdrCommand : InvokableCommand
{
    private readonly string _stableKey;
    private readonly bool _enable;
    private readonly SettingsManager _settings;
    private readonly Action _onChanged;

    public SetSingleMonitorHdrCommand(
        DisplayHdrInfo display,
        bool enable,
        SettingsManager settings,
        Action onChanged)
    {
        _stableKey = display.StableKey;
        _enable = enable;
        _settings = settings;
        _onChanged = onChanged;
        Id = enable ? HdrCommandIds.ForDisplayEnable(display.StableKey) : HdrCommandIds.ForDisplayDisable(display.StableKey);
        Name = enable ? "开启 HDR" : "关闭 HDR";
        Icon = IconHelpers.FromRelativePath(enable ? "Assets\\HdrOn.png" : "Assets\\HdrOff.png");
    }

    public override CommandResult Invoke()
    {
        var result = DisplayHdrService.SetDisplayHdr(_stableKey, _enable);
        _onChanged();
        return HdrCommandFeedback.BuildResult(result.Message, _settings.ShowToast, keepOpen: true);
    }
}

internal sealed partial class UnsupportedHdrCommand : InvokableCommand
{
    private readonly string _displayLabel;
    private readonly SettingsManager _settings;

    public UnsupportedHdrCommand(DisplayHdrInfo display, SettingsManager settings)
    {
        _displayLabel = display.DisplayLabel;
        _settings = settings;
        Id = HdrCommandIds.ForDisplayUnsupported(display.StableKey);
        Name = "不支持 HDR";
        Icon = IconHelpers.FromRelativePath("Assets\\HdrUnsupported.png");
    }

    public override CommandResult Invoke()
    {
        return HdrCommandFeedback.BuildResult(
            $"{_displayLabel} 当前不支持 HDR",
            _settings.ShowToast,
            keepOpen: true);
    }
}

internal sealed partial class SetDefaultTargetCommand : InvokableCommand
{
    private readonly string _targetValue;
    private readonly string _targetDisplayName;
    private readonly SettingsManager _settings;
    private readonly Action _onChanged;

    public SetDefaultTargetCommand(
        string targetValue,
        string targetDisplayName,
        SettingsManager settings,
        Action onChanged)
    {
        _targetValue = targetValue;
        _targetDisplayName = targetDisplayName;
        _settings = settings;
        _onChanged = onChanged;
        Id = HdrCommandIds.ForDisplaySetDefault(targetValue);
        Name = "设为默认控制目标";
        Icon = new IconInfo("\uE734"); // Star
    }

    public override CommandResult Invoke()
    {
        _settings.SetDefaultTarget(_targetValue);
        _onChanged();
        return HdrCommandFeedback.BuildResult(
            $"已将默认一键控制目标设为：{_targetDisplayName}",
            _settings.ShowToast,
            keepOpen: true);
    }
}

internal sealed partial class ToggleTargetHdrCommand : InvokableCommand
{
    private readonly SettingsManager _settings;
    private readonly Action _onChanged;
    private readonly bool _forceKeepOpen;

    public ToggleTargetHdrCommand(
        SettingsManager settings,
        Action onChanged,
        bool forceKeepOpen = false)
    {
        _settings = settings;
        _onChanged = onChanged;
        _forceKeepOpen = forceKeepOpen;
        Id = HdrCommandIds.Toggle;
        Name = "切换 HDR";
        Icon = IconHelpers.FromRelativePath("Assets\\AppIcon.png");
    }

    public override CommandResult Invoke()
    {
        var displays = DisplayHdrService.GetDisplays();
        var resolution = DisplayHdrService.ResolveTargets(displays, _settings.DefaultTarget);

        if (resolution.CurrentDisplayUnsupported && resolution.CurrentPaletteDisplay is not null)
        {
            return HdrCommandFeedback.BuildResult(
                $"当前屏幕 {resolution.CurrentPaletteDisplay.DisplayLabel} 不支持 HDR",
                _settings.ShowToast,
                keepOpen: _forceKeepOpen || !_settings.DismissAfterQuickToggle);
        }

        if (resolution.Targets.Count == 0)
        {
            return HdrCommandFeedback.BuildResult(
                "未检测到支持 HDR 的活动显示器",
                _settings.ShowToast,
                keepOpen: _forceKeepOpen || !_settings.DismissAfterQuickToggle);
        }

        // If any targeted display currently has HDR enabled, turn them off; otherwise turn them on.
        var enable = !resolution.Targets.Any(d => d.IsHdrEnabled);
        var batchResult = DisplayHdrService.SetDisplaysHdr(resolution.Targets, enable);
        _onChanged();

        var message = HdrCommandFeedback.FormatBatchMessage(batchResult, enable, resolution.ScopeLabel);
        return HdrCommandFeedback.BuildResult(
            message,
            _settings.ShowToast,
            keepOpen: _forceKeepOpen || !_settings.DismissAfterQuickToggle);
    }
}

internal sealed partial class SetBatchHdrCommand : InvokableCommand
{
    private readonly bool _enable;
    private readonly bool _allDisplays;
    private readonly SettingsManager _settings;
    private readonly Action _onChanged;
    private readonly bool _forceKeepOpen;

    public SetBatchHdrCommand(
        bool enable,
        bool allDisplays,
        SettingsManager settings,
        Action onChanged,
        bool forceKeepOpen = false)
    {
        _enable = enable;
        _allDisplays = allDisplays;
        _settings = settings;
        _onChanged = onChanged;
        _forceKeepOpen = forceKeepOpen;
        Id = allDisplays
            ? (enable ? HdrCommandIds.EnableAll : HdrCommandIds.DisableAll)
            : (enable ? HdrCommandIds.Enable : HdrCommandIds.Disable);
        Name = allDisplays
            ? (enable ? "全部开启 HDR" : "全部关闭 HDR")
            : (enable ? "开启 HDR" : "关闭 HDR");
        Icon = IconHelpers.FromRelativePath(enable ? "Assets\\HdrOn.png" : "Assets\\HdrOff.png");
    }

    public override CommandResult Invoke()
    {
        var displays = DisplayHdrService.GetDisplays();
        IReadOnlyList<DisplayHdrInfo> targets;
        string scopeLabel;

        if (_allDisplays)
        {
            targets = displays.Where(d => d.IsHdrSupported).ToList();
            scopeLabel = "所有支持 HDR 的显示器";
        }
        else
        {
            var resolution = DisplayHdrService.ResolveTargets(displays, _settings.DefaultTarget);
            if (resolution.CurrentDisplayUnsupported && resolution.CurrentPaletteDisplay is not null)
            {
                return HdrCommandFeedback.BuildResult(
                    $"当前屏幕 {resolution.CurrentPaletteDisplay.DisplayLabel} 不支持 HDR",
                    _settings.ShowToast,
                    keepOpen: _forceKeepOpen || !_settings.DismissAfterQuickToggle);
            }

            targets = resolution.Targets;
            scopeLabel = resolution.ScopeLabel;
        }

        var batchResult = DisplayHdrService.SetDisplaysHdr(targets, _enable);
        _onChanged();

        var message = HdrCommandFeedback.FormatBatchMessage(batchResult, _enable, scopeLabel);
        return HdrCommandFeedback.BuildResult(
            message,
            _settings.ShowToast,
            keepOpen: _forceKeepOpen || !_settings.DismissAfterQuickToggle);
    }
}

internal sealed partial class RefreshHdrStatusCommand : InvokableCommand
{
    private readonly SettingsManager _settings;
    private readonly Action _onRefresh;

    public RefreshHdrStatusCommand(SettingsManager settings, Action onRefresh)
    {
        _settings = settings;
        _onRefresh = onRefresh;
        Id = HdrCommandIds.Refresh;
        Name = "刷新状态";
        Icon = new IconInfo("\uE72C"); // Refresh
    }

    public override CommandResult Invoke()
    {
        _onRefresh();
        return HdrCommandFeedback.BuildResult(
            "已刷新显示器 HDR 状态",
            _settings.ShowToast,
            keepOpen: true);
    }
}
