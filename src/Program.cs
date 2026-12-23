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
            if(args is ["--install",var pid,..var rest])
            {
                _=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown,
                    Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
                var restart=rest is ["--restart",..];
                if(restart)rest=rest[1..];
                if(rest.Length!=0 && rest is not ["--target",_,_])
                    throw new InvalidDataException("Неверные параметры установки.");
                Updates.Install(Environment.ProcessPath!,int.Parse(pid),restart,rest.ElementAtOrDefault(1),
                    rest.ElementAtOrDefault(2),message=>Tell(message,true));
                return;
            }
            if(args is ["--cleanup-update",var installer])
            {
                Updates.WaitForInstaller(int.Parse(installer));
                using var lease=File.Open(Path.Combine(Data,"session.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                Updates.CleanStage(Root,Updates.Current);
                return;
            }
            if(args is ["--updated",var updater])Updates.WaitForInstaller(int.Parse(updater));
            Directory.CreateDirectory(Data);
            using var single=OpenLock(args is ["--autostart"]);
            if(single==null)return;
            Updates.CleanStage(Root,Updates.Current);
            // Recovery dialogs may be the only open windows before Main exists.
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown,
                Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
            GuideWindow.Register();
            var recovery=ProfileRecovery.Check();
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
                    if(!ImportReview.Confirm(new Library(),list))return;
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
            var main=new Main(list){SkipInitialUpdate=args is ["--update-recovery"]};
            AboutWindow.RegisterFirstOpen(main);
            main.Closing+=(_,e)=>{
                if(e.Cancel || !main.Exiting)return;
                try { Updates.OnExit(main.RestartAfterUpdate); }
                catch(Exception ex)
                {
                    e.Cancel=main.RestartAfterUpdate;
                    Tell("Не удалось запустить установку обновления.\n"+ex.Message,true);
                }
            };
            app.MainWindow=main;
            app.ShutdownMode=ShutdownMode.OnMainWindowClose;
            app.Startup+=(_,_)=>{
                main.OpenAtStartup(Startup.ForLaunch(args is ["--autostart"]));
                Startup.Listen(main);
                if(recovery.Count>0)Tell("Проверка настроек при запуске\n\n"+string.Join("\n\n",recovery));
            };
            app.Run();
            main.FinishDownload();
        }
        catch(OperationCanceledException) when(args is ["--install",..]){Environment.ExitCode=2;}
        catch(Exception ex)
        {
            Environment.ExitCode=1;
            if(args is not ["--cleanup-update",..])Tell(ex.Message,true);
        }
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
