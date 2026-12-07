using Microsoft.CommandPalette.Extensions.Toolkit;

namespace HdrToggleExtension.Helpers;

internal sealed partial class SettingsManager : JsonSettingsManager
{
    private const string NamespacePrefix = "HdrToggleExtension";

    private readonly ChoiceSetSetting _defaultTarget;
    private readonly ToggleSetting _showToast;
    private readonly ToggleSetting _dismissAfterQuickToggle;
    private readonly ToggleSetting _showDedicatedOnOffCommands;

    public event EventHandler? SettingsUpdated;

    public string DefaultTarget =>
        string.IsNullOrWhiteSpace(_defaultTarget.Value)
            ? TargetSelectionModes.Current
            : _defaultTarget.Value;

    public bool ShowToast => _showToast.Value;

    public bool DismissAfterQuickToggle => _dismissAfterQuickToggle.Value;

    public bool ShowDedicatedOnOffCommands => _showDedicatedOnOffCommands.Value;

    private static string Namespaced(string propertyName) => $"{NamespacePrefix}.{propertyName}";

    internal static string SettingsJsonPath()
    {
        var directory = Utilities.BaseSettingsPath("HdrToggleExtension");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "settings.json");
    }

    public SettingsManager()
    {
        FilePath = SettingsJsonPath();

        _defaultTarget = new ChoiceSetSetting(
            Namespaced(nameof(DefaultTarget)),
            "默认一键控制目标",
            "在命令面板主页执行「切换 / 开启 / 关闭屏幕 HDR」时默认控制的显示器",
            BuildTargetChoices())
        {
            IgnoreUnknownValue = true,
        };

        _showToast = new ToggleSetting(
            Namespaced(nameof(ShowToast)),
            "切换后显示 Toast 提示",
            "开启或关闭 HDR 后在命令面板弹出状态反馈通知",
            true);

        _dismissAfterQuickToggle = new ToggleSetting(
            Namespaced(nameof(DismissAfterQuickToggle)),
            "主页一键操作后关闭命令面板",
            "在主页执行切换/开启/关闭 HDR 后自动收起命令面板；关闭则保留面板打开",
            true);

        _showDedicatedOnOffCommands = new ToggleSetting(
            Namespaced(nameof(ShowDedicatedOnOffCommands)),
            "在主页显示独立的「开启 / 关闭 HDR」命令",
            "关闭后主页仅保留「管理屏幕 HDR」与「切换屏幕 HDR」两个入口",
            true);

        Settings.Add(_defaultTarget);
        Settings.Add(_showToast);
        Settings.Add(_dismissAfterQuickToggle);
        Settings.Add(_showDedicatedOnOffCommands);

        LoadSettings();

        Settings.SettingsChanged += (_, _) =>
        {
            SaveSettings();
            SettingsUpdated?.Invoke(this, EventArgs.Empty);
        };
    }

    public void RefreshDisplayChoices(IReadOnlyList<DisplayHdrInfo> displays)
    {
        var currentValue = _defaultTarget.Value;
        _defaultTarget.Choices = BuildTargetChoices(displays);
        if (!string.IsNullOrWhiteSpace(currentValue))
        {
            _defaultTarget.Value = currentValue;
        }
    }

    public void SetDefaultTarget(string targetValue)
    {
        _defaultTarget.Value = string.IsNullOrWhiteSpace(targetValue)
            ? TargetSelectionModes.Current
            : targetValue;
        SaveSettings();
        SettingsUpdated?.Invoke(this, EventArgs.Empty);
    }

    public string DescribeTargetSelection(IReadOnlyList<DisplayHdrInfo> displays)
    {
        return DisplayHdrService.ResolveTargets(displays, DefaultTarget).ScopeLabel;
    }

    private static List<ChoiceSetSetting.Choice> BuildTargetChoices(IReadOnlyList<DisplayHdrInfo>? displays = null)
    {
        var list = new List<ChoiceSetSetting.Choice>
        {
            new("当前屏幕 · Command Palette 所在显示器 (自动跟随)", TargetSelectionModes.Current),
            new("主显示器 (Primary Display)", TargetSelectionModes.Primary),
            new("所有支持 HDR 的显示器 (All HDR Displays)", TargetSelectionModes.All),
        };

        var activeDisplays = displays ?? DisplayHdrService.GetDisplays();
        foreach (var display in activeDisplays.Where(d => d.IsHdrSupported))
        {
            var primaryTag = display.IsPrimary ? " · 主屏" : string.Empty;
            var label = $"{display.DisplayLabel} ({display.ShortDeviceName}{primaryTag})";
            list.Add(new ChoiceSetSetting.Choice(label, display.StableKey));
        }

        return list;
    }
}
