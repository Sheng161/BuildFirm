using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BuildFirm.Desktop.ViewModels;
using BuildFirm.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BuildFirm.Desktop;

public sealed partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow { DataContext = Program.Services.GetRequiredService<ShellViewModel>() };
        base.OnFrameworkInitializationCompleted();
    }
}
