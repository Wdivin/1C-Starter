using System.IO;
using Starter;
using static Starter.Paths;

static class FullDiskChecks
{
    public static async Task Run(string root,string label)
    {
        var drive=new DriveInfo(root);
        if(root!=drive.Name || drive.VolumeLabel!=label || !label.StartsWith("Starter-") ||
            drive.TotalSize>64L*1024*1024 || drive.AvailableFreeSpace<12*1024*1024)
            throw new InvalidOperationException("Expected an isolated empty test volume.");
        string folder=Directory.CreateDirectory(Full("source")).FullName;
        string db=Path.Combine(folder,"1Cv8.1CD");
        File.WriteAllText(db,"original");
        var b=new Base{Name="sample",Folder=folder};
        var disk=Path.Combine(root,Guid.NewGuid().ToString("N"));
        var plan=new BackupPlan{Format="ZIP",Template="snapshot",Keep=1,Folders=["local",disk]};
        var old=await Backup.Save(b,new(),plan);
        var bytes=new byte[8*1024*1024];
        new Random(42).NextBytes(bytes);
        File.WriteAllBytes(db,bytes);
        using(var filler=File.Open(Path.Combine(disk,"fill.bin"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            filler.SetLength(drive.AvailableFreeSpace-2*1024*1024);
            filler.Flush(true);
            Console.WriteLine($"Test volume: {drive.TotalSize}, available: {drive.AvailableFreeSpace}, payload: {bytes.Length}");
            foreach(bool mirror in new[]{true,false})
            {
                if(!mirror)plan.Folders=[disk,"local"];
                try {await Backup.Save(b,new(),plan);throw new Exception("Disk full was not detected");}
                catch(BackupAttemptException e)
                {
                    Console.WriteLine(e.Message);
                    if(!e.Message.Contains("места"))throw;
                }
                var failed=Backup.History(b)[0];
                if(failed.Error=="" || failed.Files.Count!=(mirror?1:0) ||
                    Directory.GetFiles(disk).Any(f=>f.Contains(".partial")))throw new Exception("Unexpected history or partial files");
                foreach(var saved in old.Files.Concat(failed.Files))Backup.Verified(saved);
                Console.WriteLine("PASS  actual NTFS full, previous copies verified, no partial files: "+(mirror?"mirror":"first target"));
            }
            filler.SetLength(0);
        }
        var next=await Backup.Save(b,new(),plan);
        foreach(var saved in next.Files)Backup.Verified(saved);
        if(next.Files.Count!=2)throw new Exception("Did not recover after releasing space");
        Console.WriteLine("PASS  both destinations after freeing space");
    }
}
