using System.IO;
using Starter;
using static Starter.Paths;

static class WriteFailureChecks
{
    sealed class Steps(Action<string> callback):IProgress<BackupStep>
    {
        public void Report(BackupStep step)=>callback(step.Title);
    }

    static async Task<(Base b,BackupPlan plan,HistoryEntry old)> Fixture(string name)
    {
        var folder=Directory.CreateDirectory(Full(Path.Combine("write-tests",name))).FullName;
        File.WriteAllText(Path.Combine(folder,"1Cv8.1CD"),"previous data");
        var b=new Base{Name="sample",Folder=folder};
        var plan=new BackupPlan{Template="snapshot",Format="ZIP",Keep=1,
            Folders=[Path.Combine(folder,"one"),Path.Combine(folder,"two")]};
        var old=await Backup.Save(b,new(),plan);
        File.WriteAllText(Path.Combine(folder,"1Cv8.1CD"),"updated data");
        return (b,plan,old);
    }

    static string Index(Base b)=>Path.Combine(Data,"BackupHistory",b.Id+".json");
    static async Task<string> Failure(Base b,BackupPlan plan,Action<string>? inject=null)
    {
        try {await Backup.Save(b,new(),plan,inject==null?null:new Steps(inject));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return ex.Message;}
        return "";
    }

    public static async Task Run()
    {
        int failures=0;
        void Check(bool ok,string name)
        {
            if(!ok)failures++;
            Console.WriteLine((ok?"PASS  ":"FAIL  ")+name);
        }
        {
            var (b,p,old)=await Fixture("lost-directory");
            int exports=0;
            var message=await Failure(b,p,stage=>{
                if(stage.StartsWith("Создание ZIP"))exports++;
                if(stage.StartsWith("Проверка файла") && exports==1)
                    Directory.Move(p.Folders[0],Path.Combine(b.Folder,"detached"));
            });
            Check(message!="" && exports==1 && Directory.GetFiles(p.Folders[1]).Length==1 &&
                File.Exists(Backup.Verified(old.Files[1])),"directory lost after export never repeats the source operation");
        }
        {
            var (b,p,old)=await Fixture("history-locked");
            var path=Index(b);
            var initial=File.ReadAllText(path);
            string message;
            using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                message=await Failure(b,p);
            Check(p.Folders.All(dir=>message.Contains(Path.Combine(dir,"snapshot_1.zip"))) &&
                File.ReadAllText(path)==initial && old.Files.All(f=>File.Exists(Backup.Verified(f))),
                "locked history keeps old files and reports both completed paths");
        }
        {
            var (b,p,old)=await Fixture("lost-mirror");
            var path=Path.Combine(p.Folders[1],"snapshot_1.zip");
            var message=await Failure(b,p,stage=>{
                if(stage=="Проверка лимита хранения")File.Move(path,path+".detached");
            });
            Check(message!="" && Backup.History(b)[0].Error!="" && old.Files.All(f=>File.Exists(Full(f.Path))),
                "lost mirror before rotation prevents pruning in every folder");
        }
        {
            var (b,p,old)=await Fixture("out-of-space");
            var message=await Failure(b,p,stage=>{
                if(stage.StartsWith("Копирование в "))throw new IOException("disk full",unchecked((int)0x80070070));
            });
            var entry=Backup.History(b)[0];
            Check(message.Contains("места") && entry.Status=="Частично" && File.Exists(Backup.Verified(entry.Files.Single())) &&
                old.Files.All(f=>File.Exists(Backup.Verified(f))) && Directory.GetFiles(p.Folders[1]).Length==1,
                "disk-full simulation leaves no partial file, identifies space issue and keeps good copies");
        }
        {
            var (b,p,old)=await Fixture("unreadable");
            string message;
            using(var held=File.Open(Index(b),FileMode.Open,FileAccess.Read,FileShare.None))
                message=await Failure(b,p);
            Check(message.Contains("историю") && p.Folders.All(d=>Directory.GetFiles(d).Length==1) &&
                old.Files.All(f=>File.Exists(Backup.Verified(f))),"unreadable history stops before export");
            File.WriteAllText(Index(b),"[null]");
            message=await Failure(b,p);
            Check(message.Contains("историю") && File.ReadAllText(Index(b))=="[null]" &&
                p.Folders.All(d=>Directory.GetFiles(d).Length==1),"malformed history is preserved without rotating");
        }
        {
            var (b,p,old)=await Fixture("scheduled");
            Schedules.TestDirectory=Full("write-tests/schedule");
            try
            {
                var now=new DateTime(2026,12,21,12,0,0);
                var job=ScheduledJob.Create(b,p,new ScheduleRule{Since=now.Date,Minute=720});
                JobState? state;
                using(var held=File.Open(Index(b),FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    try {state=await Schedules.Run(job,b,p,now,()=>new());}
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){state=null;}
                }
                Check(state?.Phase==JobPhase.Failed && state.Message.Contains("snapshot_1.zip") &&
                    await Schedules.Run(job,b,p,now.AddMinutes(10),()=>new())==null &&
                    old.Files.All(f=>File.Exists(Backup.Verified(f))),
                    "history write failure does not schedule duplicate backups or report a busy database");
            }
            finally {Schedules.TestDirectory=null;}
        }
        if(failures!=0)throw new InvalidOperationException($"Failed storage checks: {failures}");
    }
}
