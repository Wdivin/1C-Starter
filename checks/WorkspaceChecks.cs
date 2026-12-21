using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;
using Forms=System.Windows.Forms;

static class WorkspaceChecks
{
    static void Check(bool condition,string label)
    {
        if(!condition)throw new Exception(label);
        Console.WriteLine("OK  "+label);
    }

    public static void Run(Library sample)
    {
        var data=Clone(sample);
        var file=data.Bases[0];
        string original=File.ReadAllText(Path.Combine(file.Folder,"1Cv8.1CD"));
        var stats=FileSummary.Read(file);
        Check(stats.Size==Cache.Format(new FileInfo(Path.Combine(file.Folder,"1Cv8.1CD")).Length)
            && stats.Modified==File.GetLastWriteTime(Path.Combine(file.Folder,"1Cv8.1CD")).ToString("dd.MM.yyyy HH:mm"),"file metadata");
        var absent=FileSummary.Read(new Base{Folder="missing"});
        Check(FileSummary.Read(data.Bases[1]) is {Size:"—",Missing:false} && absent.Missing &&
            absent.Explanation.Contains("1Cv8.1CD"),"server and missing metadata");
        var legacy=Full("legacy.json");
        File.WriteAllText(legacy,JsonSerializer.Serialize(data).Replace("\"Kind\":\"Unspecified\",",""));
        var old=Store.Read(legacy);
        Check(old.Bases.All(b=>b.Kind==BaseKind.Unspecified),"0.3 snapshot with no role");
        file.Kind=BaseKind.Production;
        Check(Protection.Changes(data,old).Single().Contains("Снимается"),"old snapshot warns before losing protection");
        var alias=Clone(file);
        alias.Id=Guid.NewGuid();alias.Kind=BaseKind.Test;alias.Folder=Path.Combine(alias.Folder,".");
        data.Bases.Add(alias);
        var keys=Protection.ProtectedKeys(data);
        Check(alias.Effective(keys)==BaseKind.Production,"alternate profiles protected");
        var copy=Backup.NewBase(file,"Тестовая","NewCopy","Копии");
        Check(copy.Kind==BaseKind.Test && copy.Effective(keys)==BaseKind.Test,"independent test copy");
        var replacement=Clone(data);
        replacement.Bases[0].Folder="Elsewhere";
        Check(Protection.Changes(data,replacement).Single().Contains("Elsewhere"),"change of production address");
        replacement.Bases.RemoveAt(0);
        Check(Protection.Changes(data,replacement).Single().Contains("исчезнет"),"production entry removal");
        string before=JsonSerializer.Serialize(file);
        data.Groups.Add(@"Проекты\Текущие");
        var from=file.Group;
        Main.MoveBase(data,file.Id,@"Проекты\Текущие");
        Main.MoveBase(data,file.Id,"");
        Check(file.Group=="" && data.Groups.Contains(from),"root drop preserves original group");
        Main.MoveBase(data,file.Id,from);
        Check(Protection.Changes(data,Clone(data)).Count==0 && before==JsonSerializer.Serialize(file)
            && File.ReadAllText(Path.Combine(file.Folder,"1Cv8.1CD"))==original,"group moves only change folder in tree");
        file.LastUsed=DateTime.Now;
        alias.LastUsed=DateTime.Now.AddMinutes(-1);
        Check(Main.Recent(data).Select(x=>x.Id).SequenceEqual(new[]{file.Id,alias.Id}),"recent order by launch");
        foreach(var platform in Platform.Installed().Where(p=>File.Exists(Path.Combine(p.Bin,"1cv8.exe"))))
        {
            var info=ClientInfo.Read(new Base{Version=platform.Release.ToString(),Bits=platform.Bits},true);
            Check(info.Details.Contains(platform.Release.ToString()) && info.Details.Contains(platform.Bits),info.Details);
        }
    }

    public static void OpenFromTray(Library library,Base copy,string title)
    {
        Updates.Source="";
        library.Groups.Add("Проверки");
        library.Bases[0].Kind=BaseKind.Production;
        copy.LastUsed=DateTime.Now;
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var first=new Main(library);
        first.Show();
        first.MoveInTree(copy.Id,"Проверки");
        var reopened=new Main(Store.Read(Store.FileName));
        reopened.Show();
        first.ExitApplication();
        reopened.WindowState=WindowState.Minimized;
        var menu=reopened.RebuildTray();
        var entry=menu.Items.OfType<Forms.ToolStripMenuItem>().Last(m=>m.Tag is Guid id && id==copy.Id);
        Check(entry.Text!.StartsWith("[Т]") && entry.ToolTipText!.Contains("Проверки"),"tray test marker after move and reload");
        entry.DropDownItems[0].PerformClick();
        reopened.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var reloaded=Store.Read(Store.FileName);
        Check(reloaded.Bases.Single(b=>b.Id==copy.Id).LastUsed>copy.LastUsed,"launch from recent registered");
        reopened.ExitApplication();
        app.Shutdown();
        for(int i=0;i<50;i++)
        {
            Thread.Sleep(500);
            foreach(var p in System.Diagnostics.Process.GetProcessesByName("1cv8"))
            {
                using(p)
                {
                    if(!p.MainWindowTitle.Contains(title))continue;
                    Console.WriteLine("PASS: client from tray "+p.MainWindowTitle);
                    p.CloseMainWindow();
                    return;
                }
            }
        }
        throw new IOException("Test client did not open.");
    }
}
