namespace CrispRun;

/// <summary>
/// Modular plugin host for CrispRun. Watches %AppData%\CrispSuite\active-plugins.json (debounced, 0% idle CPU),
/// loads enabled CrispRun plugins, and executes declarative actions (openUrl/copyText/process/powershell).
/// Powershell plugins can return stdout lines which are shown as selectable results in CrispRun.
/// </summary>
internal sealed class DynamicPluginService : MarketplacePluginService
{
}
