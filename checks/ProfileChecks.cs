using System.IO;
using System.Text.Json;
using Starter;
using static Starter.Paths;

static class ProfileChecks
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException(name);
        Console.WriteLine("PASS  "+name);
    }
    static void Reject(Action attempt,string name)
    {
        try {attempt();}
        catch(InvalidDataException){Check(true,name);return;}
        throw new InvalidOperationException(name);
    }

    internal static void Example()
    {
        Updates.Source="";
        var a=new Base{Name="Торговля",Remote=true,Server="demo.invalid",Catalog="sales",Group="Примеры",Favorite=true,Kind=BaseKind.Test};
        var b=new Base{Name="Склад",Folder=@"Примеры\Склад",Group="Примеры",Kind=BaseKind.Test,Version="8.5"};
        var data=new Library{Bases=[a,b],Groups=["Примеры"]};
        using var vault=new Vault();
        vault.Unlock(data,"demo-080");
        var accounts=new Accounts{Label="Демонстрация",Enterprise=new Login{Name="Пример",Password="test-only"},
            Others=[new UserProfile{Label="Второй профиль",Designer=new Login{Name="Разработчик"}}]};
        accounts.SaveTo(a,vault);
        Store.Save(data);
        var proposed=Clone(data);
        var item=proposed.Bases[0];
        item.Name="Торговля · филиал";
        item.Version="8.5";
        item.Platform=@"Пример\8.5\bin\1cv8.exe";
        item.Processing=@"Обработки\Отчёт.epf";
        item.Repository=@"Хранилища\Торговля";
        item.Options="/Debug";
        proposed.Bases.Add(new Base{Name="Архив",Folder=@"Примеры\Архив",Group="Примеры",Kind=BaseKind.Test});
        var snapshot=Path.Combine(Snapshots,"Проверка изменений.json");
        Atomic(snapshot,JsonSerializer.Serialize(proposed,Json));
        Check(Snapshot.Compare(data,Store.Read(snapshot)).Count(r=>r.Kind!=MatchKind.Same)==2,"example snapshot");
        Console.WriteLine("Example: "+Data);
    }

    public static async Task Run()
    {
        string root=Root;
        var schedule=Schedules.TestDirectory;
        try
        {
            Root=Directory.CreateDirectory(Full("profile-"+Guid.NewGuid().ToString("N"))).FullName;
            Schedules.TestDirectory=Full("local");
            var path=Full("1cv8.exe");
            File.WriteAllText(path,"client A");
            var plan=new BackupPlan{Name="Night",Format="DT"};
            var b=new Base{Name="North",Server="demo.invalid",Catalog="test",Remote=true,Platform=path,
                Options="/Debug",Repository="storage",Processing="local.epf",BackupPlans=[plan]};
            var other=new Base{Name="South",Folder="south"};
            var data=new Library{Bases=[b,other],Groups=["group"],TreeOrder=["B:"+other.Id]};
            const string old="fixture-old",next="fixture-new";
            using var vault=new Vault();
            vault.Unlock(data,old);
            var accounts=new Accounts{
                Enterprise=new Login{Name="synthetic-user",Password="fake-client-password"},
                Designer=new Login{Name="dev",Password="dummy-designer"},
                Repository=new Login{Name="storage",Password="dummy-storage"},
                Others=[new UserProfile{Label="another",Enterprise=new Login{Name="other",Password="dummy-secondary"}}]
            };
            accounts.SaveTo(b,vault);
            new Accounts{Windows=true,Label="windows"}.SaveTo(other,vault);
            Store.Save(data);
            var initial=File.ReadAllText(Store.FileName);

            var incoming=Clone(data);
            incoming.Bases.RemoveAt(1);
            var changed=incoming.Bases[0];
            changed.Platform=@"import\1cv8.exe";changed.Processing="external.epf";changed.Repository="remote";changed.Options="/C test";
            var view=new ImportReview(data,incoming);
            Check(view.RequiresTrust && view.Text.Contains("external.epf") && view.Text.Contains("remote") &&
                view.Text.Contains("South") && view.Text.Contains("/Debug") && !view.Text.Contains(b.Cipher!) &&
                !view.Text.Contains("fake-client-password"),"review includes changed fields and removed rows without encrypted profiles");
            view.Apply(false);
            Check(JsonSerializer.Serialize(changed)==JsonSerializer.Serialize(b),"unchecked launch settings keep local values");
            changed.Catalog="new-address";
            new ImportReview(data,incoming).Apply(false);
            Check(changed.Platform+changed.Processing+changed.Repository+changed.Options=="","new connection cannot inherit launch overrides by ID");
            changed.Platform=@"new\1cv8.exe";changed.Processing="addon.epf";
            new ImportReview(data,incoming).Apply(true);
            Check(changed.Processing=="addon.epf" && changed.Platform.EndsWith("1cv8.exe"),"explicitly confirmed import retains overrides");
            changed.Options="/UpdateDBCfg";
            Reject(()=>new ImportReview(data,incoming).Apply(true),"service command rejected even on confirmed import");
            Check(!ImportReview.Display("/UC \"secret code\" /C token=secret").Contains("secret"),"login codes masked in preview");

            var now=new DateTime(2026,12,21,15,0,0);
            var job=ScheduledJob.Create(b,plan,new ScheduleRule{Since=now.Date,Minute=900}).Permit(b,accounts.Designer);
            Schedules.Write([job]);
            var checks=new ConfigCache();
            checks.SetAuto(b,true);
            var approved=checks.AuthorizedTool(b)!;
            using(var handle=approved.Open(b))Check(handle.Name==path,"approved designer pinned for background use");
            var alternative=Clone(b);
            alternative.Platform=Path.Combine(Directory.CreateDirectory(Full("alternative")).FullName,"1cv8.exe");
            File.Copy(path,alternative.Platform);
            Check(checks.AuthorizedTool(alternative)==null && !job.Matches(alternative,plan),
                "same executable moved to another path needs approval");
            Schedules.TestDirectory=Full("other-computer");
            Check(new ConfigCache().AuthorizedTool(b)==null,"copied portable settings cannot authorize automatic login");
            Schedules.TestDirectory=Full("local");
            var stamp=File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path,"client B");File.SetLastWriteTimeUtc(path,stamp);
            try {using var unexpected=approved.Open(b);throw new Exception("Changed executable accepted");}
            catch(ToolChangedException){Check(true,"background metadata approval rejects modified client");}
            bool login=false;
            var state=await Schedules.Run(job,b,plan,now,()=>{login=true;return accounts;});
            Check(state?.Phase==JobPhase.Failed && !login && state.Message.Contains("файл программы"),
                "same path, size and date with different client content fails before credentials are requested");
            Check(Schedules.Jobs().Single() is {Grant:null,Binding:""},"changed executable suspends the job and revokes local login");
            File.WriteAllText(path,"client A");
            Schedules.Write([job]);
            var tool=Full("7z.exe");
            File.WriteAllText(tool,"fixture A");
            new ArchivePaths(tool).Save();
            var archivePlan=new BackupPlan{Format="7z"};
            var archiveJob=ScheduledJob.Create(other,archivePlan,job.Rule);
            File.WriteAllText(tool,"fixture B");
            var archiveResult=await Schedules.Run(archiveJob,other,archivePlan,now,()=>{login=true;return new();});
            Check(archiveResult?.Phase==JobPhase.Failed && !login && archiveResult.Message.Contains("файл программы"),
                "changed archive tool refused before executing a scheduled operation");
            var zip=new BackupPlan{Format="ZIP"};
            Check(new ScheduledJob(other.Id,zip.Id,ScheduledJob.Fingerprint(other,zip),new()).Matches(other,zip) &&
                !new ScheduledJob(b.Id,plan.Id,ScheduledJob.Fingerprint(b,plan),new()).Matches(b,plan),
                "legacy ZIP retained, unapproved designer paused");

            Reject(()=>PasswordChange.Save(data,"bad",next),"wrong current master password");
            Reject(()=>PasswordChange.Save(data,old,old),"unchanged master password");
            Reject(()=>PasswordChange.Save(data,old,"123"),"short master password");
            var broken=Clone(data);
            var payload=Convert.FromBase64String(broken.Bases[1].Cipher!);
            payload[^1]^=1;
            broken.Bases[1].Cipher=Convert.ToBase64String(payload);
            Reject(()=>PasswordChange.Save(broken,old,next),"broken secondary record cancels rotation");
            Check(File.ReadAllText(Store.FileName)==initial && Schedules.Jobs().Single().Grant!=null,"bad input leaves list and permissions intact");
            using(var held=File.Open(Store.FileName,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                try {PasswordChange.Save(data,old,next);throw new Exception("Locked file overwritten");}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            }
            Check(File.ReadAllText(Store.FileName)==initial && Schedules.Jobs().Single().Grant!=null &&
                new ConfigCache().AuthorizedTool(b)!=null,"failed atomic replacement rolls back local permissions");
            PasswordChange.Save(data,old,next);
            var saved=Store.Read(Store.FileName);
            using var locked=new Vault();
            Reject(()=>locked.Unlock(saved,old),"new vault rejects old password");
            locked.Unlock(saved,next);
            Check(saved.Salt!=data.Salt && saved.Check!=data.Check &&
                saved.Bases.Zip(data.Bases).All(x=>x.First.Cipher!=x.Second.Cipher &&
                    JsonSerializer.Serialize(locked.Open(x.First))==JsonSerializer.Serialize(vault.Open(x.Second))),
                "all bases, modes, storage and secondary accounts survive re-encryption");
            Check(Directory.GetFiles(Snapshots).Length>0 && Directory.GetFiles(Snapshots).All(x=>File.ReadAllText(x)==initial) &&
                !File.ReadAllText(Store.FileName).Contains("dummy-"),"original snapshot preserved, no plaintext credentials");
            Check(Schedules.Jobs().Single().Grant==null && new ConfigCache().AuthorizedTool(b)==null &&
                !job.Matches(saved.Bases[0],plan),"old background approvals revoked");

            string columns=Path.Combine(Data,"columns.json");
            string platforms=Path.Combine(Data,"platforms.json");
            string parameters=Path.Combine(Data,"parameters.json");
            const string valid="""[{"Key":"Name","Mode":"Always"}]""";
            ProfileRecovery.Write(columns,valid);
            File.WriteAllText(columns,"[null]");
            File.WriteAllText(platforms,"{");
            File.WriteAllText(parameters,"[null]");
            File.WriteAllText(Path.Combine(Data,"archivers.json"),"not-json");
            File.WriteAllText(ConfigCache.ApprovalFile,"null");
            File.WriteAllText(Schedules.Book,"[null]");
            var report=ProfileRecovery.Check();
            Check(report.Count==6 && File.ReadAllText(columns)==valid && PlatformCatalog.Manual().Length==0 &&
                File.ReadAllText(parameters)=="[]" && Directory.GetFiles(Data,"*.damaged").Length==4 &&
                ArchivePaths.Read().SevenZip==tool && File.ReadAllText(ConfigCache.ApprovalFile)=="{}",
                "corrupt settings quarantined, saved and default values recovered separately");
            Check(!Schedules.Jobs().Single().Matches(b,plan) && Schedules.Jobs().Single().Grant==null &&
                ProfileRecovery.Check().Count==0,"restored jobs are paused and recovery is idempotent");
            File.WriteAllText(Schedules.StatePath(job),"null");
            Check(ProfileRecovery.Check().Count==1 && Schedules.State(job)?.Phase==JobPhase.Failed &&
                ProfileRecovery.Check().Count==0,"corrupt job state cannot cause a duplicate on recovery");
            var index=Backup.Index(b);
            File.WriteAllText(index,"[null]");
            var original=ProfileRecovery.RestoreHistory(b);
            Check(File.ReadAllText(original)=="[null]" && Backup.History(b).Count==1 && !ProfileRecovery.CanRestoreHistory(b),
                "history recovered without overwriting damaged original");
        }
        finally {Root=root;Schedules.TestDirectory=schedule;}
    }
}
