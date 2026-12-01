using System;
using System.IO;
using System.Threading;
using Avalonia;

namespace EDToolbox
{
    internal static class Program
    {
        private static Mutex single;

        [STAThread]
        public static void Main(string[] args)
        {
            single = new Mutex(true, "ED-Toolbox-single-instance", out var first);
            if (!first) return;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject?.ToString());
            try
            {
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception e)
            {
                Log(e.ToString());
                throw;
            }
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

        private static void Log(string text)
        {
            try
            {
                var folder = EDEngineer.Outfitting.Engine.BuildStore.Folder;
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "crash.log"), DateTime.Now + "\n" + text + "\n\n");
            }
            catch
            {
                // nowhere to log
            }
        }
    }
}
