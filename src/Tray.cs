using Forms=System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace Starter;

public partial class Main
{
    static string TraySetting=>Path.Combine(Data,"tray.txt");
    bool minimizeToTray=!File.Exists(TraySetting) || File.ReadAllText(TraySetting).Trim()!="off";
    Forms.NotifyIcon? tray;
    Forms.ContextMenuStrip? trayMenu;
    System.Drawing.Icon? trayIcon;
    readonly Dictionary<string,System.Drawing.Bitmap> trayPictures=new();
    WindowState previousState=WindowState.Normal;
    internal bool TrayVisible=>tray?.Visible==true;

    void InitTray()
    {
        SourceInitialized+=(_,_)=>EnsureTray();
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized) previousState=WindowState;
            else if(minimizeToTray && !busy) Run(HideToTray);
        };
        Closed+=(_,_)=>{
            tray?.Dispose();
            tray=null;
            trayMenu?.Dispose();
            foreach(var image in trayPictures.Values)image.Dispose();
            trayPictures.Clear();
            trayIcon?.Dispose();
        };
    }

    void EnsureTray()
    {
        if(tray!=null)return;
        var uri=new Uri("/Starter;component/Starter.ico",UriKind.Relative);
        using var stream=Application.GetResourceStream(uri).Stream;
        trayIcon=new System.Drawing.Icon(stream,Forms.SystemInformation.SmallIconSize);
        trayMenu=new Forms.ContextMenuStrip();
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
        .OrderByDescending(b=>b.LastUsed).DistinctBy(b=>b.Id).Take(8).ToArray();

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
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        void Command(string caption,Action action) =>
            menu.Items.Add(caption,TrayPicture(caption),(_,_)=>Dispatcher.InvokeAsync(()=>Run(action)));
        Command("Открыть стартер",ShowFromTray);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var keys=Protection.ProtectedKeys(list);
        void Section(string caption,Base[] bases)
        {
            var section=new Forms.ToolStripMenuItem(caption,TrayPicture(caption)){Enabled=bases.Length!=0};
            menu.Items.Add(section);
            foreach(var b in bases)
            {
                string marker=b.Effective(keys) switch
                {
                    BaseKind.Production=>"[Р]  ",BaseKind.Test=>"[Т]  ",_=>""
                };
                string label=marker+(b.Group.Length>0?b.Group+"  /  ":"")+b.Name;
                var item=new Forms.ToolStripMenuItem(label.Replace("&","&&"),TrayPicture(b.Remote?"Серверная база":"Файловая база")){ToolTipText=b.Address};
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
                section.DropDownItems.Add(item);
            }
        }
        Section("Избранное",list.Bases.Where(b=>b.Favorite).OrderBy(b=>b.Name).ToArray());
        Section("Недавние",Recent(list));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Command("Выход",Close);
        return menu;
    }

    internal void ShowFromTray()
    {
        if(OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible && w is not GuideWindow) is {} dialog)
        {
            dialog.Activate();
            return;
        }
        var restore=previousState;
        if(!IsVisible || WindowState==WindowState.Minimized)
        {
            WindowState=restore;
            if(!IsVisible)Show();
            if(WindowState!=restore)WindowState=restore;
        }
        Activate();
        Bases.Focus();
    }
}
