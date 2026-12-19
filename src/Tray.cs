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
            trayMenu.Opening+=(_,_)=>RebuildTray();
            tray=new Forms.NotifyIcon{Icon=System.Drawing.SystemIcons.Application,
                Text="Стартер 1С",ContextMenuStrip=trayMenu};
            tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left) ShowFromTray();};
        }
        previousState=WindowState==WindowState.Minimized?previousState:WindowState;
        RebuildTray();
        tray.Visible=true;
        Hide();
    }

    internal static Base[] Recent(Library data)=>data.Bases.Where(b=>b.LastUsed.HasValue)
        .OrderByDescending(b=>b.LastUsed).DistinctBy(b=>b.Id).Take(8).ToArray();

    internal Forms.ContextMenuStrip RebuildTray()
    {
        var menu=trayMenu!;
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        void Command(string caption,Action action) =>
            menu.Items.Add(caption,null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(action)));
        Command("Открыть стартер",ShowFromTray);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var keys=Protection.ProtectedKeys(list);
        void Section(string caption,Base[] bases)
        {
            var section=new Forms.ToolStripMenuItem(caption){Enabled=bases.Length!=0};
            menu.Items.Add(section);
            foreach(var b in bases)
            {
                string marker=b.Effective(keys) switch
                {
                    BaseKind.Production=>"[Р]  ",BaseKind.Test=>"[Т]  ",_=>""
                };
                string label=marker+(b.Group.Length>0?b.Group+"  /  ":"")+b.Name;
                var item=new Forms.ToolStripMenuItem(label.Replace("&","&&")){ToolTipText=b.Address};
                void StartFromTray(bool designer)
                {
                    if(b.Cipher!=null && vault.Locked) ShowFromTray();
                    StartSession(b,Launch.Build(b,Credentials(b),designer));
                }
                item.DropDownItems.Add("1С:Предприятие",null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFromTray(false))));
                item.DropDownItems.Add("Конфигуратор",null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>StartFromTray(true))));
                if(b.Cipher!=null)
                    item.DropDownItems.Add("Выбрать пользователя…",null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>{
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
        Show();
        WindowState=previousState;
        Activate();
        if(tray!=null)tray.Visible=false;
        Bases.Focus();
    }
}
