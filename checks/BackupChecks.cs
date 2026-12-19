using System.IO;
using Starter;
using static Starter.Paths;

static class BackupChecks
{
    static void Verify(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
        Console.WriteLine("OK  "+message);
    }

    public static async Task Run(Base source)
    {
        var b=Clone(source);
        var p=new BackupPlan{Name="Архив",Template="{Prefix}_{IBName}_{Script}",Prefix="Тест",Format="ZIP",Keep=2,Folders=["First","Second","Third"]};
        b.BackupPlans.Add(p);b.SelectedPlan=p.Id;
        Verify(BackupPlan.Active(Clone(b)).Id==p.Id && p.FileName(b,DateTime.Now)=="Тест_"+b.Name+"_Архив.zip","portable plan and template");
        var first=await Backup.Save(b,new(),p);
        Verify(first.Files.Count==3 && first.Files.All(f=>f.Hash==first.Files[0].Hash && File.Exists(Backup.Verified(f))),"3 verified targets");
        var other=Clone(p);
        other.Id=Guid.NewGuid();
        var independent=await Backup.Save(b,new(),other);
        var protectedCopy=await Backup.Save(b,new(),p,purpose:"Страховочная");
        var second=await Backup.Save(b,new(),p);
        var third=await Backup.Save(b,new(),p);
        Verify(first.Files.All(f=>!File.Exists(Full(f.Path))) &&
               second.Files.Concat(third.Files).Concat(independent.Files).Concat(protectedCopy.Files).All(f=>File.Exists(Backup.Verified(f))),
               "retention respects scenario, target and safety copies");
        var archive=Backup.Verified(third.Files[2]);
        var copy=Backup.NewBase(b,"Отдельная копия","Копии\\Другая папка","Копии");
        await Backup.CreateCopy(b,new(),copy,archive);
        Verify(copy.Id!=b.Id && copy.Cipher==null && copy.Options=="" && copy.Repository=="" &&
               File.ReadAllText(Path.Combine(Full(copy.Folder),"1Cv8.1CD"))=="test file content","isolated ZIP database");
        try {await Backup.CreateCopy(b,new(),copy,archive);throw new Exception("overwrote existing folder");}
        catch(IOException){}
        var damaged=Full(second.Files[0].Path);
        File.WriteAllText(damaged,"foreign");
        try {Backup.Verified(second.Files[0]);throw new Exception("corruption accepted");}
        catch(IOException){}
        try {await Backup.Save(b,new(),p);throw new Exception("no retention warning");}
        catch(IOException) {}
        Verify(File.ReadAllText(damaged)=="foreign","changed file protected from pruning");
        File.WriteAllText(Full("blocked"),"file");
        p.Folders=["First","blocked","Third"];
        try {await Backup.Save(b,new(),p);throw new Exception("partial job reported success");}
        catch(IOException){}
        var latest=Backup.History(b).First();
        Verify(latest.Files.Count==2 && latest.Error!="" && File.Exists(archive),"partial failure keeps older files");
        b.Name="Переименована";
        Verify(Backup.History(b).Count>0 && Backup.History(copy).Count==0,"history is per ID");
    }
}
