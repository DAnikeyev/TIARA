using Microsoft.Maui.Hosting;

namespace Tiara.Mobile;

/// <summary>
/// The MAUI entry point (Step 20): nothing to register — the game composes itself
/// from <see cref="Tiara.Core"/> plus the thin services in <c>Services/</c>, so the
/// builder only needs the app class. UI is built in C# (no XAML) to keep the mobile
/// frontend one small, self-contained subtree.
/// </summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder()
            .UseMauiApp<App>()
            .Build();
}
