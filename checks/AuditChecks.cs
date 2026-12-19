using System.IO;
using Starter;
using static Starter.Paths;

static class AuditChecks
{
    public static async Task Run()
    {
        var errors=new List<string>();
        void Expect(bool ok,string test)
        {
            Console.WriteLine((ok?"PASS  ":"FAIL  ")+test);
            if(!ok)errors.Add(test);
        }
        var dir=Directory.CreateDirectory(Full("audit")).FullName;
        var cache=Directory.CreateDirectory(Path.Combine(dir,Guid.NewGuid().ToString("D"))).FullName;
        var database=Path.Combine(cache,"1Cv8.1CD");
        File.WriteAllText(database,"test fixture");
        Cache.Clear(cache,false);
        Expect(File.Exists(database),"cache skips a folder containing an infobase");

        var db=Directory.CreateDirectory(Path.Combine(dir,"source")).FullName;
        var b=new Base{Folder=db,Name="Test",Platform=Path.Combine(dir,"1cv8.exe")};
        File.WriteAllBytes(b.Platform,[]);
        File.WriteAllText(Path.Combine(db,"1Cv8.1CD"),"fake db");
        var plan=new BackupPlan{Format="ZIP",Template="latest",Keep=1,Folders=[Path.Combine(dir,"backups")]};
        var first=await Backup.Save(b,new(),plan);
        File.Move(Full(first.Files[0].Path),Path.Combine(dir,"moved.zip"));
        try
        {
            var second=await Backup.Save(b,new(),plan);
            Expect(first.Files[0].Path!=second.Files[0].Path && File.Exists(Backup.Verified(second.Files[0])),
                "a missing old file cannot cause rotation of the newly created backup");
        }
        catch(IOException){Expect(false,"rotation after manual move");}

        var profile=new Library{Bases=[b]};
        using var vault=new Vault();
        vault.Unlock(profile,"test-phrase");
        var users=new Accounts{Designer=new Login{Name="test-user",Password="dummy"}};
        users.SaveTo(b,vault);
        var dt=new BackupPlan();
        var job=ScheduledJob.Create(b,dt,new ScheduleRule()).Permit(b,users.Designer);
        vault.Open(b).SaveTo(b,vault);
        Expect(job.LoginFor(b,dt,null)?.Designer.Name=="test-user","unchanged credentials keep local schedule grant");
        var config=new ConfigCache();
        config.SetAuto(b,true);
        var changed=Clone(b);
        changed.Platform=Full(@"other\1cv8.exe");
        Expect(config.Get(changed)?.Auto!=true,"different client needs fresh background consent");

        var json=Path.Combine(dir,"bad.json");
        File.WriteAllText(json,"""{"Schema":1,"Bases":[{"Name":"bad","Folder":"db","Group":null}]}""");
        bool refused=false;
        try {Store.Read(json);}catch(InvalidDataException){refused=true;}
        Expect(refused,"invalid tree rejected before saving a restored list");
        b.Options="/UpdateDBCfg";
        refused=false;
        try {Launch.Build(b,users,true);}catch(InvalidDataException){refused=true;}
        Expect(refused,"ordinary launch does not accept a database update command");
        if(File.Exists(Path.GetFullPath(@"..\..\..\..\Releases\release.json",AppContext.BaseDirectory)))
        {
            Updates.Source=Path.GetFullPath(@"..\..\..\..\Releases",AppContext.BaseDirectory);
            Expect(Updates.Check(new Version(0,0,0,0)) && Updates.Pending!=null,"valid local update staged");
            Updates.Source="";
            Expect(Updates.Pending==null,"disabled updates cancel pending installation");
        }
        if(errors.Count!=0)throw new InvalidOperationException(string.Join(", ",errors));
    }
}
