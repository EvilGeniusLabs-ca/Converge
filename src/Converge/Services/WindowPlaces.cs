using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Converge.Data;

namespace Converge.Services
{
    // Where the main window was, kept in converge.config (appearance.md:
    // Persistence): the window opens before the database is unlocked. Tests use a
    // fake.
    public interface IWindowPlaces
    {
        WindowPlace? MainWindow { get; }

        void SaveMainWindow(WindowPlace place);
    }

    public sealed class ConfigWindowPlaces(string configPath) : IWindowPlaces
    {
        public WindowPlace? MainWindow => AppConfig.Load(configPath).MainWindow;

        public void SaveMainWindow(WindowPlace place)
        {
            var config = AppConfig.Load(configPath);
            config.MainWindow = place;
            try
            {
                config.Save(configPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Could not save the window's place in {Path}", configPath);
            }
        }
    }

    // Putting a window back where it was, and reading where it is. Visual only.
    public static class WindowPlacing
    {
        // Puts the window at the place if its title bar would land on a screen that
        // is still there; false otherwise (a monitor unplugged since), and the
        // caller places it as for a first opening
        public static bool TryPlace(Window window, WindowPlace? place)
        {
            if (place is null || place.Width < 100 || place.Height < 100)
                return false;
            var titleBar = new PixelRect(place.X, place.Y, 200, 30);
            var onScreen = false;
            foreach (var screen in window.Screens.All)
                onScreen |= screen.WorkingArea.Intersects(titleBar);
            if (!onScreen)
                return false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(place.X, place.Y);
            window.Width = place.Width;
            window.Height = place.Height;
            if (place.Maximized)
                window.WindowState = WindowState.Maximized;
            return true;
        }

        // Follows a window's place while it is a normal window, so a maximised or
        // full-screen window is remembered by the place it returns to
        public static Func<WindowPlace> Track(Window window)
        {
            var normal = new WindowPlace(window.Position.X, window.Position.Y, (int)window.Width, (int)window.Height);
            void Update()
            {
                if (window.WindowState == WindowState.Normal && window.Width > 0 && window.Height > 0)
                    normal = new WindowPlace(window.Position.X, window.Position.Y, (int)window.Bounds.Width, (int)window.Bounds.Height);
            }
            window.PositionChanged += (_, _) => Update();
            window.Resized += (_, _) => Update();
            window.Opened += (_, _) => Update();
            return () => normal with { Maximized = window.WindowState == WindowState.Maximized };
        }
    }
}
