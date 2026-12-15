namespace MauiGprDemo.WinUI;

public sealed partial class App : MauiWinUIApplication
{
    public App() => InitializeComponent();

    protected override MauiApp CreateMauiApp() => global::MauiGprDemo.MauiProgram.CreateMauiApp();
}
