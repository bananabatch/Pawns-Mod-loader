// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace PhoneTest;

/// <summary>This program under the name adb, to try how the real one is started, read and stopped.</summary>
static class PretendAdb
{
    public static int Run(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        switch (args[0])
        {
            case "version":
                Console.WriteLine($"Android Debug Bridge version 1.0.{File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "version.txt"))}\r\nVersion 1-2");
                return 0;
            case "words": // what arrives here
                foreach (string arg in args) Console.Write(arg.Replace("\n", "\\n") + "\n");
                return 3;
            case "flood": // more than a pipe holds, on both sides at once
                for (int i = 0; i < 20000; i++) { Console.Out.Write("out line that is not short " + i + "\r\n"); Console.Error.Write("error line that is not short " + i + "\n"); }
                return 0;
            case "wait":
                Console.WriteLine("started");
                Thread.Sleep(60000);
                return 0;
            case "input": // ends only when nobody can type any more
                Console.WriteLine("read " + Console.In.ReadToEnd().Length);
                return 0;
            case "read":
                var buffer = new byte[1 << 20];
                using (FileStream file = File.OpenRead(args[1]))
                    for (int n = 0; file.Read(buffer) > 0; n++) if (n % 8 == 0) Thread.Sleep(400);
                Console.Write("\r[ 50%] half\r[100%] all\nSuccess\n");
                return 0;
            case "leave": // starts a background part the simple way, which then keeps the pipes open
            case "start-server":
                string folder = AppContext.BaseDirectory;
                if (args[0] == "start-server") File.WriteAllText(Path.Combine(folder, "server.txt"), Environment.GetEnvironmentVariable("ADB_MDNS_AUTO_CONNECT"));
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "stay") { UseShellExecute = false });
                Console.WriteLine("left one behind");
                return 0;
            case "stay":
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "stay.txt"), Environment.ProcessId.ToString());
                Thread.Sleep(15000);
                return 0;
        }
        return 1;
    }
}
