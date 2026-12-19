using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Starter;
using static Starter.Paths;

static class ArchiveChecks
{
    static void Check(bool ok,string title)
    {
        if(!ok)throw new Exception(title);
        Console.WriteLine("OK  "+title);
    }
    static byte[] Hash(string dir)
    {
        using var input=File.OpenRead(Path.Combine(Full(dir),"1Cv8.1CD"));
        return SHA256.HashData(input);
    }
    public static async Task Run(string? rar=null,bool real=false)
    {
        var b=new Base{Name="Файловая 8.5",Version="8.5",Folder="Тестовая база",Cipher="not used"};
        Directory.CreateDirectory(Full(b.Folder));
        string db=Path.Combine(Full(b.Folder),"1Cv8.1CD");
        if(real)await Backup.CreateEmpty(b);
        else File.WriteAllBytes(db,RandomNumberGenerator.GetBytes(1024*1024+17));
        byte[] original=Hash(b.Folder);
        var tools=new ArchivePaths(Rar:rar??"");
        tools.Save();
        foreach(var format in new[]{"7z","RAR"})
        {
            var plan=new BackupPlan{Name="Тест",Format=format,Keep=1,Folders=["Архивы 1","Копии 2"],Template="{IBName}_{Script}"};
            try {plan.Validate(new Base{Remote=true});throw new Exception("accepted server archive");}
            catch(InvalidDataException){}
            ArchiveTool writer;
            try {writer=tools.Resolve(format);}
            catch(FileNotFoundException) when(!real)
            {
                try {await Backup.Save(b,new(),plan);throw new Exception("unexpected success without tool");}
                catch(IOException e){Check(e.Message.Contains(".exe") && Backup.History(b).First().Files.Count==0,"unavailable "+format);}
                continue;
            }
            Console.WriteLine("Writer: "+Path.GetFileName(writer.Exe));
            var first=await Backup.Save(b,new(),plan);
            Check(first.Files.Count==2 && first.Files[0].Hash==first.Files[1].Hash,format+" mirrored");
            using(var locked=File.Open(db,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            {
                try {await Backup.Save(b,new(),plan);throw new Exception("accepted occupied database");}
                catch(IOException e){Check(e.Message.Contains("занята") && File.Exists(Backup.Verified(first.Files[0])),format+" busy base preserves old files");}
            }
            var keep=await Backup.Save(b,new(),plan);
            Check(first.Files.All(x=>!File.Exists(Full(x.Path))),format+" retention");
            var path=Backup.Verified(keep.Files[1]);
            var copy=Backup.NewBase(b,"Восстановление "+format,"Копии баз\\"+format,"Копии");
            await Backup.CreateCopy(b,new(),copy,path);
            Check(Hash(copy.Folder).SequenceEqual(original) && Hash(b.Folder).SequenceEqual(original) && copy.Cipher==null,
                format+" exact binary restore");
            Console.WriteLine("Reader: "+Path.GetFileName(tools.Resolve(format,true).Exe));
            if(real)
            {
                var metadata=await ConfigReader.Read(copy,new(),CancellationToken.None);
                Check(metadata.Name!="",format+" restored base read by Designer 8.5");
            }
            if(format=="RAR")
            {
                var readerDir=Directory.CreateDirectory(Full("RAR standalone")).FullName;
                await ArchiveTool.Extract(path,readerDir,null,writer);
                Check(Hash(readerDir).SequenceEqual(original),"restore via Rar.exe without 7-Zip");
                string unrar=Path.Combine(Path.GetDirectoryName(writer.Exe)!,"UnRAR.exe");
                if(File.Exists(unrar))
                {
                    var dir=Directory.CreateDirectory(Full("UnRAR standalone")).FullName;
                    await ArchiveTool.Extract(path,dir,null,new ArchiveTool(unrar));
                    Check(Hash(dir).SequenceEqual(original),"restore via UnRAR.exe");
                }
            }
            var damaged=Full("damaged."+format.ToLowerInvariant());
            File.Copy(path,damaged);
            using(var file=File.OpenWrite(damaged))file.SetLength(30);
            var invalid=Backup.NewBase(b,"Ошибка","Broken-"+format,"");
            bool rejected=false;
            try{await Backup.CreateCopy(b,new(),invalid,damaged);}
            catch(Exception ex) when(ex is IOException or InvalidDataException){rejected=true;}
            Check(rejected && !Directory.Exists(Full(invalid.Folder)),format+" truncated archive rejected");
            await CheckExternal(writer,format,b,original);
        }
    }

    static async Task CheckExternal(ArchiveTool writer,string format,Base b,byte[] original)
    {
        var baseDir=Directory.CreateDirectory(Full("Внешние "+format)).FullName;
        Directory.CreateDirectory(Path.Combine(baseDir,"Данные"));
        File.Copy(Path.Combine(Full(b.Folder),"1Cv8.1CD"),Path.Combine(baseDir,"Данные","1cv8.1cd"));
        File.WriteAllText(Path.Combine(baseDir,"unrelated.txt"),"skip");
        var archive=Full("Внешний файл."+format.ToLowerInvariant());
        async Task Pack(string member)
        {
            var info=new ProcessStartInfo(writer.Exe){UseShellExecute=false,WorkingDirectory=baseDir,
                CreateNoWindow=true,RedirectStandardOutput=true,ArgumentList={"a",archive,member,"unrelated.txt"}};
            using var process=Process.Start(info)!;
            await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            await process.WaitForExitAsync();
            Check(process.ExitCode==0,format+" external fixture");
        }
        await Pack(@"Данные\1cv8.1cd");
        var destination=Directory.CreateDirectory(Full("Из папки "+format)).FullName;
        await ArchiveTool.Extract(archive,destination,null,writer);
        Check(Directory.GetFiles(destination).Length==1 && Hash(destination).SequenceEqual(original),
            format+" nested 1CD only");
        File.Copy(Path.Combine(Full(b.Folder),"1Cv8.1CD"),Path.Combine(baseDir,"1Cv8.1CD"));
        await Pack("1Cv8.1CD");
        var empty=Directory.CreateDirectory(Full("Ambiguous "+format)).FullName;
        try{await ArchiveTool.Extract(archive,empty,null);throw new Exception("Multiple databases accepted");}
        catch(InvalidDataException){Check(!Directory.EnumerateFileSystemEntries(empty).Any(),format+" ambiguous archive rejected");}
    }
}
