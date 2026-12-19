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
            using var single=OpenLock();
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
            app.Run(new Main(list));
            Updates.OnExit();
        }
        catch(Exception ex){Tell(ex.Message,true);}
    }
    static FileStream? OpenLock()
    {
        try{return File.Open(Path.Combine(Data,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){Tell("Список уже открыт, выполняется резервная копия или папка недоступна для записи.");return null;}
    }
}
