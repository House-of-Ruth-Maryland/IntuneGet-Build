using System.Diagnostics;
using System.Runtime.InteropServices;
using Snooze;

if(args.Length==1 && args[0]=="--self-test") { Dialog.ValidateLayout();return; }
if(!OperatingSystem.IsWindows() || args.Length!=2 || args[0]!="--campaign" || !Guid.TryParseExact(args[1],"D",out _))return;
string campaign=args[1];
using var mutex=new Mutex(true,@"Local\IntuneGetSnoozePilot.Ui."+campaign,out bool first);
if(!first)return;
try
{
    string pipe=Platform.UiPrefix+Process.GetCurrentProcess().SessionId;
    while(true)
    {
        try
        {
            var view=Platform.Call(pipe,new Request("Status",campaign)).GetAwaiter().GetResult();
            if(!view.Ok){Thread.Sleep(15000);continue;}
            if(view.State=="Ready")return;
            if(view.State=="AwaitingChoice")
            {
                int choice=Dialog.Show(view);
                string action=choice switch{100=>"InstallNow",101=>"Hour",102=>"Tomorrow",_=>"Dismiss"};
                var reply=Platform.Call(pipe,new Request("Choose",campaign,view.Digest,view.Revision,view.Challenge,Guid.NewGuid().ToString("D"),action)).GetAwaiter().GetResult();
                if(reply.Ok&&reply.State=="Ready")return;
            }
        }
        catch { /* Missing/untrusted service never authorizes installation. UI stays quiet and retries. */ }
        Thread.Sleep(5000);
    }
}
finally{mutex.ReleaseMutex();}

static class Dialog
{
    // TASKDIALOGCONFIG and TASKDIALOG_BUTTON use the Win32 header's one-byte packing.
    // Source: Microsoft.Windows.CsWin32 generated bindings in source.dot.net.
    public static void ValidateLayout()
    {
        if(Marshal.SizeOf<Config>()!=(IntPtr.Size==8?160:96) ||
           Marshal.SizeOf<Button>()!=4+IntPtr.Size ||
           Marshal.OffsetOf<Config>(nameof(Config.Parent)).ToInt32()!=4 ||
           Marshal.OffsetOf<Button>(nameof(Button.Text)).ToInt32()!=4)
            throw new InvalidOperationException("Native task dialog interop layout mismatch.");
    }
    public static int Show(View view)
    {
        ValidateLayout();
        var buttons=new List<(int Id,string Text)>{(100,"Install now")};
        if(view.Hour!=null)buttons.Add((101,"Remind me in an hour"));if(view.Tomorrow!=null)buttons.Add((102,"Tomorrow at 9 a.m."));
        IntPtr memory=Marshal.AllocHGlobal(Marshal.SizeOf<Button>()*buttons.Count);var strings=new List<IntPtr>();
        Callback callback=(window,notification,elapsed,extra,data)=>
        {if(notification==4&&elapsed.ToInt64()>=600000)SendMessage(window,0x0400+102,new IntPtr(2),IntPtr.Zero);return 0;};
        try
        {
            for(int i=0;i<buttons.Count;i++)
            {var ptr=Marshal.StringToHGlobalUni(buttons[i].Text);strings.Add(ptr);Marshal.StructureToPtr(new Button{Id=buttons[i].Id,Text=ptr},IntPtr.Add(memory,i*Marshal.SizeOf<Button>()),false);}
            string count=view.Remaining<0?"Reminders are limited by the saved cutoff.":$"Reminder choices remaining: {view.Remaining}.";
            string cutoff=view.Deadline is null?"":$" No more postponements after {DateTimeOffset.FromUnixTimeMilliseconds(view.Deadline.Value).ToLocalTime():g}.";
            var config=new Config {Size=(uint)Marshal.SizeOf<Config>(),Flags=0x0008|0x0800,CommonButtons=8,Title="IntuneGet companion pilot - harmless target",
                Main=view.DisplayName,Content="Choose when to be reminded. Tomorrow means 9 a.m. on this computer's own clock.\n\n"+count+cutoff+
                "\n\nInstall now releases this test campaign for Intune reevaluation. Installation is not yet verified. This is an isolated test.",
                ButtonCount=(uint)buttons.Count,Buttons=memory,DefaultButton=101,Callback=callback,Width=320};
            int result=TaskDialogIndirect(ref config,out int pressed,out _,out _);GC.KeepAlive(callback);
            // A failed native call is not a user dismissal and must not alter the ledger.
            Marshal.ThrowExceptionForHR(result);
            return pressed;
        }
        finally{foreach(var ptr in strings)Marshal.FreeHGlobal(ptr);Marshal.FreeHGlobal(memory);}
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]struct Button{public int Id;public IntPtr Text;}
    delegate int Callback(IntPtr window,uint notification,IntPtr wParam,IntPtr lParam,IntPtr data);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode,Pack=1)]struct Config
    {
        public uint Size;public IntPtr Parent,Instance;public uint Flags,CommonButtons;
        [MarshalAs(UnmanagedType.LPWStr)]public string? Title;public IntPtr Icon;
        [MarshalAs(UnmanagedType.LPWStr)]public string? Main;
        [MarshalAs(UnmanagedType.LPWStr)]public string? Content;
        public uint ButtonCount;public IntPtr Buttons;public int DefaultButton;public uint RadioCount;public IntPtr Radios;public int DefaultRadio;
        [MarshalAs(UnmanagedType.LPWStr)]public string? Verification;
        [MarshalAs(UnmanagedType.LPWStr)]public string? Expanded;
        [MarshalAs(UnmanagedType.LPWStr)]public string? ExpandedControl;
        [MarshalAs(UnmanagedType.LPWStr)]public string? CollapsedControl;
        public IntPtr FooterIcon;[MarshalAs(UnmanagedType.LPWStr)]public string? Footer;
        public Callback? Callback;public IntPtr CallbackData;public uint Width;
    }
    [DllImport("comctl32.dll",CharSet=CharSet.Unicode,PreserveSig=true)]static extern int TaskDialogIndirect(ref Config config,out int button,out int radio,[MarshalAs(UnmanagedType.Bool)]out bool verified);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
}
