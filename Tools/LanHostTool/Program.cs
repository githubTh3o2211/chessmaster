using System;
using System.Linq;
using System.Threading;
using ChessMaster.GameClient;
using ChessMaster.Lan;
using ChessMaster.Protocol;

/// <summary>Kopfloser LAN-Host fuer Interoperabilitaetstests: Selbsttest, danach 12 s Ankuendigung.</summary>
static class Program
{
    static int Main(string[] args)
    {
        using (var host = new LanHost("Tool", 0))
        using (var c = new ServerConnection(() => new DotNetSocketTransport()))
        {
            c.Connect(host.LocalUrl, () => "0123456789abcdef0123", "Tool");
            for (int i = 0; i < 500 && c.State != ConnectionState.Online; i++) { c.Update(i * 10); Thread.Sleep(10); }
            Console.WriteLine("SELBSTTEST " + (c.State == ConnectionState.Online ? "OK" : "FEHLER") + " auf " + Environment.Version + " Mono=" + (Type.GetType("Mono.Runtime") != null));
            host.Advertise("Interop.Test", new TimeControl(300, 2), false);
            using (var browser = new LanBrowser())
            {
                Thread.Sleep(3000);
                Console.WriteLine("BROWSER " + string.Join("; ", browser.Services.Select(s => s.Url + " " + s.Get("name"))));
                Thread.Sleep(args.Length > 0 ? int.Parse(args[0]) : 9000);
            }
            return c.State == ConnectionState.Online ? 0 : 1;
        }
    }
}
