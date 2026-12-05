// Harmless target only. No interactive UI, arbitrary command or application payload.
using System;
using System.Diagnostics;
using System.IO;
internal static class HarmlessTarget {
    public static int Main(string[] args) {
        if(args.Length>1 || (args.Length==1 && args[0]!="--uninstall"))return 2;
        string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,args.Length==1?"Uninstall.ps1":"Install.ps1");
        var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy AllSigned -File \""+script+"\"");
        start.UseShellExecute=false;start.CreateNoWindow=true;
        using(var process=Process.Start(start)){process.WaitForExit();return process.ExitCode;}
    }
}
