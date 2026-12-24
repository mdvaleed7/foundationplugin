using System.IO;
using System.Windows;

namespace FoundationDesigner.RaftGui;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app=new Application();
        if(args.Length is 2 && args[0]=="--render-smoke")
        {
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            app.Dispatcher.InvokeAsync(async ()=>{
                try { await new MainWindow().SmokeRenderAsync(args[1]); app.Shutdown(0); }
                catch(Exception e) {
                    Directory.CreateDirectory(args[1]);
                    File.WriteAllText(Path.Combine(args[1],"smoke-error.txt"),e.ToString());
                    app.Shutdown(1);
                }
            });
            return app.Run();
        }
        return app.Run(new MainWindow());
    }
}
