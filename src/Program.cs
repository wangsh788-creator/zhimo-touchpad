using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("指墨 · 触控板手写")]
[assembly: AssemblyProduct("指墨")]
[assembly: AssemblyDescription("用 Windows 中文手写识别器在触控板上写字")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: AssemblyFileVersion("1.1.1.0")]
[assembly: InternalsVisibleTo("ZhiMo.Tests")]

namespace ZhiMo
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool trayOnly = args.Length == 1 && args[0] == LoginStartup.Argument;
            using (var instance = new Mutex(true, @"Local\ZhiMo.Touchpad.07D6E0F8", out bool first))
            {
                if (!first)
                {
                    if (!trayOnly && Desktop.ShowHome != 0)
                        Desktop.PostMessage(new IntPtr(0xffff), Desktop.ShowHome, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }
                MainWindow main = null;
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    main = new MainWindow();
                    app.MainWindow = main;
                    if (trayOnly)
                    {
                        main.StartInTray();
                        return app.Run();
                    }
                    return app.Run(main);
                }
                catch (Exception ex)
                {
                    main?.StopInput();
                    MessageBox.Show("指墨无法继续运行，已释放触控板。\n" + ex.GetBaseException().Message,
                        "指墨", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return 1;
                }
                finally { main?.Cleanup(); }
            }
        }
    }
}
