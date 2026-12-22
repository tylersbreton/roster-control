using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>
/// The tests check the Windows app's keys and texts (Ctrl+K, "this PC") wherever they run, so they pass on the Mac too;
/// <see cref="MacTests"/> turns the Mac on where it checks the Mac's.
/// </summary>
[SetUpFixture]
public sealed class WindowsWording
{
    [OneTimeSetUp]
    public void AsOnWindows() => DeviceInfo.IsMac = false;
}
