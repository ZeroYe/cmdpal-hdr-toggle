using HdrToggleExtension.Commands;
using HdrToggleExtension.Helpers;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace HdrToggleExtension.Pages;

internal sealed partial class HdrMonitorsPage : ListPage
{
    private readonly SettingsManager _settings;
    private readonly Action _onStateChanged;
    private readonly Action<IReadOnlyList<DisplayHdrInfo>> _onDisplaysQueried;

    public HdrMonitorsPage(
        SettingsManager settings,
        Action onStateChanged,
        Action<IReadOnlyList<DisplayHdrInfo>> onDisplaysQueried)
    {
        _settings = settings;
        _onStateChanged = onStateChanged;
        _onDisplaysQueried = onDisplaysQueried;

        Id = "ZeroYe.HdrToggleExtension.MonitorsPage";
        Icon = IconHelpers.FromRelativePath("Assets\\AppIcon.png");
        Title = "屏幕 HDR 管理 (HDR Displays)";
        Name = "打开 HDR 管理";
        PlaceholderText = "搜索显示器名称、HDR、开启、关闭...";
    }

    public override IListItem[] GetItems()
    {
        var displays = DisplayHdrService.GetDisplays();
        _settings.RefreshDisplayChoices(displays);
        _onDisplaysQueried(displays);

        var items = new List<IListItem>(displays.Count + 4);
        var refreshShortcut = KeyChordHelpers.FromModifiers(ctrl: true, alt: false, shift: false, win: false, vkey: VirtualKey.R, scanCode: 0);

        if (displays.Count == 0)
        {
            items.Add(new ListItem(new RefreshHdrStatusCommand(_settings, NotifyAllChanged))
            {
                Section = "显示器列表",
                Title = "未检测到活动显示器",
                Subtitle = "点击重新扫描 Windows 显示配置 (Refresh)",
                Icon = new IconInfo("\uE72C"),
            });
        }
        else
        {
            var currentDefault = _settings.DefaultTarget;
            var currentPaletteDisplay = DisplayHdrService.FindCommandPaletteDisplay(displays);
            var orderedDisplays = displays
                .OrderByDescending(d => currentPaletteDisplay is not null &&
                    string.Equals(d.StableKey, currentPaletteDisplay.StableKey, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(d => d.IsPrimary)
                .ThenByDescending(d => d.IsHdrSupported)
                .ToList();

            foreach (var display in orderedDisplays)
            {
                var isCurrentPaletteScreen = currentPaletteDisplay is not null &&
                    string.Equals(display.StableKey, currentPaletteDisplay.StableKey, StringComparison.OrdinalIgnoreCase);
                items.Add(BuildMonitorItem(display, currentDefault, isCurrentPaletteScreen, refreshShortcut));
            }
        }

        var hdrDisplays = displays.Where(d => d.IsHdrSupported).ToList();
        var enabledCount = hdrDisplays.Count(d => d.IsHdrEnabled);

        if (hdrDisplays.Count > 0)
        {
            items.Add(new ListItem(new SetBatchHdrCommand(enable: true, allDisplays: true, _settings, NotifyAllChanged, forceKeepOpen: true))
            {
                Section = "快捷操作",
                Title = "开启所有支持 HDR 的显示器 (Enable All HDR)",
                Subtitle = $"Turn On All HDR · 当前 {enabledCount}/{hdrDisplays.Count} 台已开启",
                Icon = IconHelpers.FromRelativePath("Assets\\HdrOn.png"),
            });

            items.Add(new ListItem(new SetBatchHdrCommand(enable: false, allDisplays: true, _settings, NotifyAllChanged, forceKeepOpen: true))
            {
                Section = "快捷操作",
                Title = "关闭所有显示器的 HDR (Disable All HDR)",
                Subtitle = $"Turn Off All HDR · 当前 {enabledCount}/{hdrDisplays.Count} 台已开启",
                Icon = IconHelpers.FromRelativePath("Assets\\HdrOff.png"),
            });
        }

        items.Add(new ListItem(new RefreshHdrStatusCommand(_settings, NotifyAllChanged))
        {
            Section = "快捷操作",
            Title = "刷新显示器状态 (Refresh)",
            Subtitle = "重新检测已连接的显示器与当前 HDR 状态",
            Icon = new IconInfo("\uE72C"),
        });

        items.Add(new ListItem(_settings.Settings.SettingsPage)
        {
            Section = "快捷操作",
            Title = "扩展设置 (Settings)",
            Subtitle = $"默认一键控制目标：{_settings.DescribeTargetSelection(displays)}",
            Icon = new IconInfo("\uE713"),
        });

        return items.ToArray();
    }

    private ListItem BuildMonitorItem(
        DisplayHdrInfo display,
        string currentDefault,
        bool isCurrentPaletteScreen,
        KeyChord refreshShortcut)
    {
        var tags = new List<ITag>(5);

        if (!display.IsHdrSupported)
        {
            tags.Add(new Tag("不支持 HDR")
            {
                Foreground = ColorHelpers.FromRgb(248, 113, 113),
                Background = ColorHelpers.FromArgb(45, 239, 68, 68),
            });
        }
        else if (display.IsHdrEnabled)
        {
            tags.Add(new Tag("HDR 已开启")
            {
                Foreground = ColorHelpers.FromRgb(74, 222, 128),
                Background = ColorHelpers.FromArgb(45, 34, 197, 94),
            });
        }
        else
        {
            tags.Add(new Tag("HDR 已关闭")
            {
                Foreground = ColorHelpers.FromRgb(156, 163, 175),
                Background = ColorHelpers.FromArgb(45, 107, 114, 128),
            });

            if (display.IsWcgActive)
            {
                tags.Add(new Tag("ACM")
                {
                    Foreground = ColorHelpers.FromRgb(96, 165, 250),
                    Background = ColorHelpers.FromArgb(40, 59, 130, 246),
                });
            }
        }

        if (isCurrentPaletteScreen)
        {
            tags.Add(new Tag("当前屏幕")
            {
                Foreground = ColorHelpers.FromRgb(56, 189, 248),
                Background = ColorHelpers.FromArgb(45, 14, 165, 233),
            });
        }

        if (display.IsPrimary)
        {
            tags.Add(new Tag("主屏")
            {
                Foreground = ColorHelpers.FromRgb(251, 191, 36),
                Background = ColorHelpers.FromArgb(40, 245, 158, 11),
            });
        }

        var isDefaultTarget =
            string.Equals(currentDefault, display.StableKey, StringComparison.OrdinalIgnoreCase) ||
            (display.IsPrimary && display.IsHdrSupported && string.Equals(currentDefault, TargetSelectionModes.Primary, StringComparison.OrdinalIgnoreCase)) ||
            (isCurrentPaletteScreen && display.IsHdrSupported && string.Equals(currentDefault, TargetSelectionModes.Current, StringComparison.OrdinalIgnoreCase));

        if (isDefaultTarget)
        {
            tags.Add(new Tag("默认目标")
            {
                Foreground = ColorHelpers.FromRgb(253, 186, 116),
                Background = ColorHelpers.FromArgb(40, 249, 115, 22),
            });
        }

        ICommand primaryCommand = display.IsHdrSupported
            ? new ToggleSingleMonitorHdrCommand(display, _settings, NotifyAllChanged)
            : new UnsupportedHdrCommand(display, _settings);

        var iconPath = !display.IsHdrSupported
            ? "Assets\\HdrUnsupported.png"
            : display.IsHdrEnabled
                ? "Assets\\HdrOn.png"
                : "Assets\\HdrOff.png";

        var moreCommands = new List<IContextItem>();
        if (display.IsHdrSupported)
        {
            moreCommands.Add(new CommandContextItem(new SetSingleMonitorHdrCommand(display, enable: true, _settings, NotifyAllChanged))
            {
                Title = "开启此屏幕 HDR (Enable HDR)",
                Subtitle = display.DisplayLabel,
            });
            moreCommands.Add(new CommandContextItem(new SetSingleMonitorHdrCommand(display, enable: false, _settings, NotifyAllChanged))
            {
                Title = "关闭此屏幕 HDR (Disable HDR)",
                Subtitle = display.DisplayLabel,
            });
            moreCommands.Add(new CommandContextItem(new SetDefaultTargetCommand(display.StableKey, display.DisplayLabel, _settings, NotifyAllChanged))
            {
                Title = "设为默认一键控制目标",
                Subtitle = $"主页切换 / 开启 / 关闭 HDR 时将默认控制 {display.DisplayLabel}",
            });
        }

        moreCommands.Add(new CommandContextItem(new RefreshHdrStatusCommand(_settings, NotifyAllChanged))
        {
            Title = "刷新显示器状态",
            RequestedShortcut = refreshShortcut,
        });

        var title = string.Equals(display.DisplayLabel, display.ShortDeviceName, StringComparison.OrdinalIgnoreCase)
            ? display.DisplayLabel
            : $"{display.DisplayLabel} ({display.ShortDeviceName})";

        return new ListItem(primaryCommand)
        {
            Section = "显示器列表",
            Title = title,
            Subtitle = display.FormatSpecs(),
            Icon = IconHelpers.FromRelativePath(iconPath),
            Tags = tags.ToArray(),
            MoreCommands = moreCommands.ToArray(),
        };
    }

    internal void Refresh() => RaiseItemsChanged();

    private void NotifyAllChanged()
    {
        RaiseItemsChanged();
        _onStateChanged();
    }
}
