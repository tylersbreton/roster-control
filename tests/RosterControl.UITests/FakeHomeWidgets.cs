using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>
/// The home-screen widgets in memory: off by default (the tests run as the Windows app, which has none); a test turns it
/// on and reads what the app hands them.
/// </summary>
public sealed class FakeHomeWidgets : IHomeWidgets
{
    public bool IsSupported { get; set; }
    public List<string> Published { get; } = [];
    public string? Last => Published.Count > 0 ? Published[^1] : null;

    public void Publish(string json) => Published.Add(json);
}
