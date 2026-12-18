using Forms=System.Windows.Forms;

namespace Starter;

public partial class Main
{
    static string TraySetting=>Path.Combine(Data,"tray.txt");
    bool minimizeToTray=!File.Exists(TraySetting) || File.ReadAllText(TraySetting).Trim()!="off";
    Forms.NotifyIcon? tray;
    Forms.ContextMenuStrip? trayMenu;
    WindowState previousState=WindowState.Normal;

    void InitTray()
    {
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized) previousState=WindowState;
            else if(minimizeToTray && !busy) Run(HideToTray);
        };
        Closed+=(_,_)=>{
            tray?.Dispose();
            trayMenu?.Dispose();
        };
    }

    void HideToTray()
    {
        if(busy || !IsVisible) return;
        if(tray==null)
        {
            trayMenu=new Forms.ContextMenuStrip();
            tray=new Forms.NotifyIcon{Icon=System.Drawing.SystemIcons.Application,
                Text="Стартер 1С",ContextMenuStrip=trayMenu};
            tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left) ShowFromTray();};
        }
        previousState=WindowState==WindowState.Minimized?previousState:WindowState;
        var menu=trayMenu!;
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        void Command(string caption,Action action) =>
            menu.Items.Add(caption,null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(action)));
        Command("Открыть стартер",ShowFromTray);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Избранное").Enabled=false;
        var favorites=list.Bases.Where(b=>b.Favorite).OrderBy(b=>b.Name).ToArray();
        if(favorites.Length==0)menu.Items.Add("Нет избранных баз").Enabled=false;
        foreach(var b in favorites)
        {
            string label=(b.Group.Length>0?b.Group+"  /  ":"")+b.Name;
            var item=new Forms.ToolStripMenuItem(label.Replace("&","&&")){ToolTipText=b.Address};
            void StartFavorite(bool designer)
            {
                if(b.Cipher!=null && vault.Locked) ShowFromTray();
                StartSession(b,Launch.Build(b,Credentials(b),designer));
            }
            item.DropDownItems.Add("1С:Предприятие",null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFavorite(false))));
            item.DropDownItems.Add("Конфигуратор",null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFavorite(true))));
            menu.Items.Add(item);
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        Command("Выход",Close);
        tray.Visible=true;
        Hide();
    }

    internal void ShowFromTray()
    {
        Show();
        WindowState=previousState;
        Activate();
        if(tray!=null)tray.Visible=false;
        Bases.Focus();
    }
}
