using System.IO;
using Starter;
using static Starter.Paths;

static class IntegrityChecks
{
    static void Expect(bool condition,string name)
    {
        if(!condition)throw new InvalidOperationException(name);
        Console.WriteLine("OK  "+name);
    }

    public static async Task Run()
    {
        var b=new Base{Name="Проверка файла",Folder="Целостность",BackupDir="Safety",Kind=BaseKind.Production};
        Directory.CreateDirectory(Full(b.Folder));
        var file=Path.Combine(Full(b.Folder),"1Cv8.1CD");
        var sample=new IntegrityTarget(file,"stub","8.5");
        try {sample.Inspect();throw new Exception("missing file accepted");}
        catch(FileNotFoundException){}
        File.WriteAllText(file,"test database contents");
        long length=sample.Inspect();
        Expect(length>0,"closed file available");
        using(var open=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite))
        {
            try {sample.Inspect();throw new Exception("busy file accepted");}
            catch(IOException ex){Expect(ex.Message.Contains("занята"),"open session rejected");}
        }
        var server=Clone(b);server.Remote=true;
        try {IntegrityTarget.Resolve(server);throw new Exception("server passed to chdbfl");}
        catch(InvalidOperationException ex){Expect(ex.Message.Contains("файловых"),"server rejected");}
        var missing=Clone(b);
        missing.Platform=Full(@"MissingTool\1cv8.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(missing.Platform)!);
        File.WriteAllText(missing.Platform,"stub");
        try {IntegrityTarget.Resolve(missing);throw new Exception("missing checker accepted");}
        catch(FileNotFoundException ex){Expect(ex.Message.Contains("chdbfl.exe"),"missing tool reported");}

        var progress=new Progress<BackupStep>();
        var backup=await sample.SafetyCopy(b,progress);
        Expect(Backup.History(b).Single().Purpose=="Перед исправлением" && File.Exists(Full(backup.Path)),"physical ZIP tracked in history");
        File.WriteAllText(file,"Test database contents");
        try {IntegrityTarget.VerifyOriginal(file,backup);throw new Exception("changed source accepted");}
        catch(IOException ex){Expect(ex.Message.Contains("отличается"),"same length changed source rejected");}
        File.AppendAllText(Full(backup.Path),"changed");
        try {IntegrityTarget.VerifyOriginal(file,backup);throw new Exception("bad ZIP accepted");}
        catch(IOException ex){Expect(ex.Message.Contains("изменён"),"changed ZIP rejected");}

        foreach(var p in Platform.Installed().Where(x=>x.Thick && File.Exists(Path.Combine(x.Bin,"chdbfl.exe"))))
        {
            b.Platform=p.PathTo(false);
            var tool=IntegrityTarget.Resolve(b);
            Expect(tool.Tool==Path.Combine(p.Bin,"chdbfl.exe") && tool.Version==p.Release.ToString(),"checker selected for "+p.Release);
            string temp="";
            await tool.Run(b,false,progress,(path,safety)=>{
                temp=path;
                Expect(path!=file && safety=="" && File.ReadAllText(path)==File.ReadAllText(file),"checker receives an isolated copy");
                File.WriteAllText(path,"edits to the isolated copy");
                return Task.CompletedTask;
            });
            Expect(!File.Exists(temp) && File.ReadAllText(file)=="Test database contents","temporary edits cannot change source");
            bool opened=false;
            await tool.Run(b,true,progress,(path,safety)=>{
                Expect(path==file && File.Exists(safety),"repair follows verified backup");
                opened=true;
                return Task.CompletedTask;
            });
            Expect(opened,"repair callback");
            var blocked=Clone(b);
            blocked.BackupDir="not a directory";
            File.WriteAllText(Full(blocked.BackupDir),"blocked");
            try {await tool.Run(blocked,true,progress,(_,_)=>throw new Exception("repair without backup"));}
            catch(IOException){Console.WriteLine("OK  failed backup blocks repair");}
        }
    }
}
