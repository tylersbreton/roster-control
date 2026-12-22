using Avalonia.Input;
using RosterControl.Desktop.Services;
using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>The Mac app's keys and wording, checked on any system.</summary>
[TestFixture]
public sealed class MacTests
{
    [Test]
    public void Shortcut_names_follow_the_Mac()
    {
        string Mac(string text) => MacShortcutText.Apply(text, text);
        Assert.That(Mac("Search champions, pages and actions (Ctrl+K)"), Is.EqualTo("Search champions, pages and actions (⌘K)"));
        Assert.That(Mac("Ctrl+click selects · Ctrl + drop copies"), Is.EqualTo("⌘-click selects · ⌥ + drop copies"));
        Assert.That(Mac("• Drag cards between groups to move them (hold Ctrl to copy); drag a card back onto the pool to remove it."),
            Does.Contain("(hold ⌥ to copy)"));
        Assert.That(Mac("Ctrl+Tab"), Is.EqualTo("⌃Tab"));
        Assert.That(Mac("Ctrl+= / Ctrl+- / Ctrl+0"), Is.EqualTo("⌘= / ⌘- / ⌘0"));
        Assert.That(Mac("Alt+←"), Is.EqualTo("⌘["));
        Assert.That(Mac("Exit full screen (Esc or F11)"), Is.EqualTo("Exit full screen (Esc or ⌃⌘F)"));
        Assert.That(Mac("Ctrl K"), Is.EqualTo("⌘K"));
        Assert.That(Mac("Win rate by patch"), Is.EqualTo("Win rate by patch"), "only shortcut names change");
        Assert.That(MacShortcutText.Apply(MacShortcutText.HotkeyHelp, "Utilise Ctrl, Alt ou Win avec une lettre"),
            Is.EqualTo("Utilise ⌃, ⌥ ou ⌘ avec une lettre"));
        // Translations keep "Ctrl" as written, so the German text changes the same way.
        Assert.That(MacShortcutText.Apply("Bold (Ctrl+B)", "Fett (Ctrl+B)"), Is.EqualTo("Fett (⌘B)"));
    }

    [Test]
    public void Translations_use_Mac_shortcut_names_only_on_a_Mac()
    {
        var was = DeviceInfo.IsMac;
        try
        {
            DeviceInfo.IsMac = true;
            Assert.That(Localizer.Instance.Translate("Page · Ctrl+1"), Does.EndWith("⌘1"));
            Assert.That(DeviceInfo.CommandKey, Is.EqualTo(KeyModifiers.Meta));
            Assert.That(DeviceInfo.CopyDropKey, Is.EqualTo(KeyModifiers.Alt));
            DeviceInfo.IsMac = false;
            Assert.That(Localizer.Instance.Translate("Page · Ctrl+1"), Does.EndWith("Ctrl+1"));
            Assert.That(DeviceInfo.CommandKey, Is.EqualTo(KeyModifiers.Control));
        }
        finally
        {
            DeviceInfo.IsMac = was;
        }
    }

    [Test]
    public void Texts_that_say_PC_or_Windows_have_the_Macs_wording_only_on_a_Mac()
    {
        var was = DeviceInfo.IsMac;
        try
        {
            const string link = "Link (works on this PC)";
            DeviceInfo.IsMac = true;
            Assert.That(Localizer.Instance.Translate(link), Is.EqualTo("Link (works on this Mac)"));
            DeviceInfo.IsMac = false;
            Assert.That(Localizer.Instance.Translate(link), Is.EqualTo(link));
        }
        finally
        {
            DeviceInfo.IsMac = was;
        }
        // Each Windows text is still one the app shows (a reworded text would leave its Mac version unused), and no
        // Mac version says PC except "(a streaming PC)", which is the other computer.
        using var strings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../tools/i18n/strings.json")));
        var shown = strings.RootElement.EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToHashSet();
        foreach (var (windows, mac) in MacText.All)
        {
            Assert.That(shown, Does.Contain(windows), windows);
            Assert.That(System.Text.RegularExpressions.Regex.IsMatch(mac.Replace("(a streaming PC)", ""), @"\bPCs?\b|Windows"), Is.False, mac);
        }
    }

    [Test]
    public void Quick_look_shortcut_is_stored_and_shown_the_Mac_way()
    {
        var gesture = new KeyGesture(Key.Space, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.That(HotkeyText.Format(gesture, mac: true), Is.EqualTo("Shift+Cmd+Space"));
        Assert.That(HotkeyText.TryParse("Shift+Cmd+Space", out var parsed), Is.True, "stored text parses back");
        Assert.That(parsed.KeyModifiers, Is.EqualTo(KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.That(HotkeyText.Display("Cmd+Shift+Space", mac: true), Is.EqualTo("⇧⌘Space"));
        Assert.That(HotkeyText.Display("Ctrl+Shift+Space", mac: false), Is.EqualTo("Ctrl+Shift+Space"));
        Assert.That(HotkeyText.Format(gesture, mac: false), Is.EqualTo("Shift+Win+Space"));

        // Digits are stored by key name, so they read back (Windows too), and shown as the digit.
        var nine = new KeyGesture(Key.D9, KeyModifiers.Control | KeyModifiers.Alt);
        Assert.That(HotkeyText.Format(nine, mac: false), Is.EqualTo("Ctrl+Alt+D9"));
        Assert.That(HotkeyText.TryParse("Ctrl+Alt+D9", out var back) && back.Key == Key.D9, Is.True);
        Assert.That(HotkeyText.Display("Ctrl+Alt+D9", mac: false), Is.EqualTo("Ctrl+Alt+9"));
        Assert.That(HotkeyText.Display("Ctrl+Alt+D9", mac: true), Is.EqualTo("⌃⌥9"));
    }

    [Test]
    public void Mac_hot_keys_use_Apple_key_codes()
    {
        Assert.That(MacGlobalHotkey.KeyCode(Key.A), Is.EqualTo(0x00u));
        Assert.That(MacGlobalHotkey.KeyCode(Key.Z), Is.EqualTo(0x06u));
        Assert.That(MacGlobalHotkey.KeyCode(Key.Q), Is.EqualTo(0x0Cu));
        Assert.That(MacGlobalHotkey.KeyCode(Key.D9), Is.EqualTo(0x19u));
        Assert.That(MacGlobalHotkey.KeyCode(Key.Space), Is.EqualTo(0x31u));
        Assert.That(MacGlobalHotkey.KeyCode(Key.F12), Is.EqualTo(0x6Fu));
        Assert.That(MacGlobalHotkey.KeyCode(Key.F24), Is.Null, "Mac keyboards stop at F20");
        Assert.That(MacGlobalHotkey.Modifiers(KeyModifiers.Meta | KeyModifiers.Shift), Is.EqualTo(0x300u));
        Assert.That(MacGlobalHotkey.Modifiers(KeyModifiers.Control | KeyModifiers.Alt), Is.EqualTo(0x1800u));
        // Every key Settings accepts has a Mac key code, except F21–F24.
        foreach (var key in Enum.GetValues<Key>().Where(k => HotkeyText.VirtualKey(k) != 0 && k is < Key.F21 or > Key.F24))
            Assert.That(MacGlobalHotkey.KeyCode(key), Is.Not.Null, key.ToString());
    }
}
