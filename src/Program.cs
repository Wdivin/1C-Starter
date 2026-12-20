namespace Starter;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--scheduled"])
        {
            try {Environment.ExitCode=WindowsSchedule.RunHidden();}
            catch(Exception ex)
            {
                Environment.ExitCode=1;
                try {Schedules.Alert(ex.Message);}catch { /* No UI in the Windows task. */ }
            }
            return;
        }
        try
        {
            if(args is ["--install", var pid]) { Updates.Install(int.Parse(pid));return; }
            Directory.CreateDirectory(Data);
            using var single=OpenLock(args is ["--autostart"]);
            if(single==null)return;
            var app=new Application {Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
            GuideWindow.Register();
            Library list;
            if(File.Exists(Store.FileName))
            {
                try {list=Store.Read(Store.FileName);}
                catch(Exception ex)
                {
                    Tell("Не удалось прочитать список. Выберите резервную копию.\n"+ex.Message,true);
                    var file=FileDialog("Список стартера|*.json",Snapshots);
                    if(file==null)return;
                    list=Store.Read(file);
                    File.Copy(Store.FileName,Store.FileName+"."+Guid.NewGuid()+".damaged");
                    Store.Save(list,true);
                }
            }
            else
            {
                list=new();
                if(File.Exists(Standard))
                {
                    var old=Full(@"..\..\Original\SMSettings\"+Environment.UserName+@"\v8config.smc");
                    var doc=V8List.Open(Standard);
                    list.Bases=Import.FromList(doc,old).DistinctBy(x=>x.Id).ToList();
                    list.Groups=doc.Groups.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
                Store.Save(list);
            }
            var main=new Main(list);
            app.MainWindow=main;
            app.Startup+=(_,_)=>{
                main.OpenAtStartup(Startup.Mode);
                Startup.Listen(main);
            };
            app.Run();
            Updates.OnExit();
        }
        catch(Exception ex){Tell(ex.Message,true);}
    }
    internal static FileStream? OpenLock(bool atLogon)
    {
        bool retry=true;
        while(true)
        {
            try{return File.Open(Path.Combine(Data,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException ex) when(Schedules.IsBusy(ex))
            {
                // Both the backup task and the shortcut can be started at sign-in.
                if(atLogon && (retry || WindowsSchedule.Running))
                {
                    retry=false;
                    Thread.Sleep(500);
                    continue;
                }
                if(!atLogon && !Startup.ActivateRunning())
                    Tell("Список уже открыт или выполняется резервная копия.");
                return null;
            }
        }
    }
}
