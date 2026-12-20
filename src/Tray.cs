using Forms=System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Starter;

public partial class Main
{
    const int TrayLimit=10;
    static string TraySetting=>Path.Combine(Data,"tray.txt");
    static string MinimizeAfterLaunchSetting=>Path.Combine(Data,"minimize-after-launch.txt");
    bool minimizeToTray=!File.Exists(TraySetting) || File.ReadAllText(TraySetting).Trim()!="off";
    bool minimizeAfterLaunch=File.Exists(MinimizeAfterLaunchSetting) && File.ReadAllText(MinimizeAfterLaunchSetting).Trim()=="on";
    bool exitRequested;
    bool restoring;
    Forms.NotifyIcon? tray;
    Forms.ContextMenuStrip? trayMenu;
    System.Drawing.Icon? trayIcon;
    System.Drawing.Font? trayHeading;
    readonly Dictionary<string,System.Drawing.Bitmap> trayPictures=new();
    WindowState previousState=WindowState.Normal;
    internal bool TrayVisible=>tray?.Visible==true;

    void InitTray()
    {
        Exit.Click+=(_,_)=>ExitApplication();
        Closing+=(_,e)=>{
            if(exitRequested || !TrayVisible)return;
            e.Cancel=true;
            // Wait for WPF to finish cancelling the close before changing visibility.
            Dispatcher.InvokeAsync(()=>{if(TrayVisible)HideToTray();},System.Windows.Threading.DispatcherPriority.Send);
        };
        SourceInitialized+=(_,_)=>EnsureTray();
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized) previousState=WindowState;
            else if(minimizeToTray && !busy && !restoring) Run(HideToTray);
        };
        Closed+=(_,_)=>{
            tray?.Dispose();
            tray=null;
            trayMenu?.Dispose();
            trayHeading?.Dispose();
            foreach(var image in trayPictures.Values)image.Dispose();
            trayPictures.Clear();
            trayIcon?.Dispose();
        };
    }

    internal void ExitApplication()
    {
        if(busy || scheduledKey!=null)
        {
            Tell("Дождитесь завершения операции.");
            return;
        }
        exitRequested=true;
        try {Close();}
        finally {exitRequested=false;}
    }

    void EnsureTray()
    {
        if(tray!=null)return;
        var uri=new Uri("/Starter;component/Starter.ico",UriKind.Relative);
        using var stream=Application.GetResourceStream(uri).Stream;
        trayIcon=new System.Drawing.Icon(stream,Forms.SystemInformation.SmallIconSize);
        trayMenu=new Forms.ContextMenuStrip{ShowItemToolTips=true};
        trayHeading=new System.Drawing.Font(trayMenu.Font,System.Drawing.FontStyle.Bold);
        trayMenu.Opening+=(_,e)=>{
            if(busy || OwnedWindows.OfType<Window>().Any(w=>w.IsVisible && w is not GuideWindow))
            {e.Cancel=true;return;}
            RebuildTray();
        };
        tray=new Forms.NotifyIcon{Icon=trayIcon,Text="Стартер 1С",ContextMenuStrip=trayMenu};
        tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left) ShowFromTray();};
        RebuildTray();
        tray.Visible=true;
    }

    void HideToTray()
    {
        if(busy || !IsVisible)return;
        EnsureTray();
        var restore=WindowState==WindowState.Minimized?previousState:WindowState;
        Hide();
        previousState=restore;
    }

    internal static Base[] Recent(Library data)=>data.Bases.Where(b=>b.LastUsed.HasValue)
        .OrderByDescending(b=>b.LastUsed).DistinctBy(b=>b.Id).Take(TrayLimit).ToArray();

    internal static Base[] TrayFavorites(Library data)=>
        new TreeLayout(data,data.Bases.Where(b=>b.Favorite),false).Children("",true)
            .Take(TrayLimit).Select(row=>row.Item!).ToArray();

    System.Drawing.Bitmap? TrayPicture(string command)
    {
        if(trayPictures.TryGetValue(command,out var cached))return cached;
        if(command=="Открыть стартер")return trayPictures[command]=trayIcon!.ToBitmap();
        var source=MenuArt.Source(command);
        if(source==null)return null;
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())dc.DrawImage(source,new Rect(0,0,16,16));
        var pixels=new RenderTargetBitmap(16,16,96,96,PixelFormats.Pbgra32);
        pixels.Render(visual);
        var rect=new System.Drawing.Rectangle(0,0,16,16);
        var bitmap=new System.Drawing.Bitmap(16,16,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data=bitmap.LockBits(rect,System.Drawing.Imaging.ImageLockMode.WriteOnly,bitmap.PixelFormat);
        try {pixels.CopyPixels(Int32Rect.Empty,data.Scan0,data.Stride*16,data.Stride);}
        finally {bitmap.UnlockBits(data);}
        return trayPictures[command]=bitmap;
    }

    internal Forms.ContextMenuStrip RebuildTray()
    {
        var menu=trayMenu!;
        menu.SuspendLayout();
        try {FillTray(menu);}
        finally {menu.ResumeLayout();}
        return menu;
    }

    void FillTray(Forms.ContextMenuStrip menu)
    {
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        void Command(string caption,Action action) =>
            menu.Items.Add(caption,TrayPicture(caption),(_,_)=>Dispatcher.InvokeAsync(()=>Run(action)));
        Command("Открыть стартер",ShowFromTray);
        var favorites=TrayFavorites(list);
        var recent=Recent(list);
        var repeated=favorites.Concat(recent).DistinctBy(b=>b.Id)
            .GroupBy(b=>b.Name,StringComparer.CurrentCultureIgnoreCase)
            .Where(group=>group.Count()>1).Select(group=>group.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var keys=Protection.ProtectedKeys(list);
        void Section(string caption,Base[] bases)
        {
            if(bases.Length==0)return;
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(new Forms.ToolStripLabel(caption.ToUpperInvariant(),TrayPicture(caption)){
                Font=trayHeading,ForeColor=System.Drawing.Color.FromArgb(49,96,134),
                TextAlign=System.Drawing.ContentAlignment.MiddleLeft,Padding=new Forms.Padding(2,2,0,2)
            });
            foreach(var b in bases)
            {
                string marker=b.Effective(keys) switch
                {
                    BaseKind.Production=>"[Р]  ",BaseKind.Test=>"[Т]  ",_=>""
                };
                var fullName=(b.Group.Length>0?b.Group+"  /  ":"")+b.Name;
                var label=marker+(repeated.Contains(b.Name)?fullName:b.Name);
                var item=new Forms.ToolStripMenuItem(label.Replace("&","&&"),TrayPicture(b.Remote?"Серверная база":"Файловая база")){
                    Tag=b.Id,ToolTipText=fullName+"\n"+b.Address};
                void StartFromTray(bool designer)
                {
                    if(b.Cipher!=null && vault.Locked) ShowFromTray();
                    StartSession(b,Launch.Build(b,Credentials(b),designer));
                }
                item.DropDownItems.Add("1С:Предприятие",TrayPicture("1С:Предприятие"),(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFromTray(false))));
                item.DropDownItems.Add("Конфигуратор",TrayPicture("Конфигуратор"),(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFromTray(true))));
                if(b.Cipher!=null)
                    item.DropDownItems.Add("Выбрать пользователя…",TrayPicture("Выбрать пользователя…"),(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>{
                        ShowFromTray();
                        ChooseUser(b);
                    })));
                menu.Items.Add(item);
            }
        }
        Section("Избранное",favorites);
        Section("Недавние",recent);
        menu.Items.Add(new Forms.ToolStripSeparator());
        Command("Настройки…",()=>{ShowFromTray();Settings();});
        Command("Выход",ExitApplication);
    }

    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    const int RestoreWindow=9; // SW_RESTORE

    static void BringForward(Window window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        window.Activate();
        if(GetForegroundWindow()==handle || window.Topmost)return;

        // A restore can leave the window behind the app that was just launched.
        // Raise it for this explicit request only. Never keep it pinned or poll for focus.
        try {window.Topmost=true;}
        finally {window.Topmost=false;}
        window.Activate();
    }

    internal void ShowFromTray()
    {
        if(OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible && w is not GuideWindow) is {} dialog)
        {
            BringForward(dialog);
            return;
        }
        var restore=previousState;
        restoring=true;
        try
        {
            if(!IsVisible)Show();
            // WPF can report Normal while Windows still considers the HWND iconic.
            var handle=new WindowInteropHelper(this).Handle;
            if(IsIconic(handle))ShowWindow(handle,RestoreWindow);
            if(WindowState!=restore)WindowState=restore;
        }
        finally {restoring=false;}
        BringForward(this);
        Bases.Focus();
    }
}
