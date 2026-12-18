using System.IO;
using System.Text.Json;
using Starter;
using static Starter.Paths;

static class DailyUse
{
    static void Check(bool condition,string name)
    {
        if(!condition)throw new Exception(name);
        Console.WriteLine("OK  "+name);
    }

    public static void Run(Base original,Accounts logins)
    {
        var cache=Directory.CreateDirectory(Full(Guid.NewGuid().ToString())).FullName;
        var nested=Directory.CreateDirectory(Path.Combine(cache,"nested")).FullName;
        File.WriteAllBytes(Path.Combine(nested,"save.PFL"),new byte[800]);
        File.WriteAllBytes(Path.Combine(cache,"data"),new byte[300]);
        using(var locked=File.Create(Path.Combine(nested,"in-use")))
        {
            locked.SetLength(75);
            var size=Cache.Measure(cache);
            Check(size.Bytes==1175 && size.Profiles==800,"cache size and profiles");
            var freed=Cache.Clear(cache,true);
            Check(freed.Bytes==300 && freed.Skipped==1 && File.Exists(Path.Combine(nested,"save.PFL")),"locked file skipped");
        }
        Check(Cache.Clear(cache,false).Bytes==875 && !Directory.Exists(cache),"cache full clean");
        try {Cache.Clear(Root,false);throw new Exception("accepted unsafe path");}catch(IOException){}

        var current=new Library();
        var older=new Library();
        using var key=new Vault();
        using var oldKey=new Vault();
        key.Unlock(current,"destination");
        oldKey.Unlock(older,"source-pass");
        var kept=Clone(original);
        kept.Name="Текущая";kept.Favorite=false;
        key.Seal(kept,logins);
        current.Bases.Add(kept);
        var changed=Clone(kept);changed.Name="Раньше";changed.Favorite=true;
        oldKey.Seal(changed,logins);
        var missing=new Base{Name="Восстановить",Folder="Demo2",Group="Работа",Favorite=true};
        oldKey.Seal(missing,logins);
        older.Bases.AddRange([missing,changed,new Base{Folder=kept.Folder,Name="Другой профиль"}]);
        var rows=Snapshot.Compare(current,older);
        Check(rows.Select(r=>r.Kind).SequenceEqual(new[]{MatchKind.Missing,MatchKind.SameAddress,MatchKind.Changed}),"snapshot conflict and missing selection");
        var result=Snapshot.Merge(current,older,[missing],true,(vault,list)=>vault.Unlock(list,list==older?"source-pass":"destination"));
        Check(result.Bases.Count==2 && result.Bases[0].Name=="Текущая" && !result.Bases[0].Favorite &&
            result.Bases[1].Favorite && result.Bases[1].Group=="Работа" && key.Open(result.Bases[1]).Designer.Password==logins.Designer.Password,
            "selective restore and re-encryption");
        var plain=Snapshot.Merge(current,older,[missing,changed],false,(_,_)=>throw new Exception("unexpected prompt"));
        Check(plain.Bases[1].Cipher==null && plain.Bases[0].Cipher==kept.Cipher && current.Bases.Count==1,"merge without credentials");
        var blank=new Library();
        var adopted=Snapshot.Merge(blank,older,[missing],true,(_,_)=>throw new Exception("unexpected prompt"));
        Check(adopted.Check==older.Check && oldKey.Open(adopted.Bases[0]).Enterprise.Name==logins.Enterprise.Name,"first vault restored");
        Store.Save(current);
        Store.Save(result,true);
        Check(Directory.GetFiles(Snapshots,"* Перед восстановлением *.json").Any(f=>Store.Read(f).Bases[0].Name=="Текущая"),"pre-restore snapshot");

        var line=Parameters.Append("/Debug",new LaunchKey("/Out","output","file"),@"C:\Два слова\");
        Check(Launch.Parse(line).SequenceEqual(new[]{"/Debug","/Out",@"C:\Два слова\"}),"argument escaping");
        foreach(var item in Parameters.BuiltIn) Launch.Parse(Parameters.Append("",item,"test"));
        try {Parameters.Append("",new LaunchKey("/P","pwd","value"),"test");throw new Exception("password in options");}
        catch(InvalidDataException){}
        var demo=Clone(original);
        demo.Platform=Full("1cv8.exe");
        File.WriteAllBytes(demo.Platform,[]);
        demo.WindowsAuth=true;
        var before=JsonSerializer.Serialize(new{demo,logins});
        var once=Starter.Main.BuildOnce(demo,logins,true,1,new Login{Name="Другой",Password="once-only"},true);
        Check(once.ArgumentList.Contains("Другой") && once.ArgumentList.Contains("once-only") && !once.ArgumentList.Contains(logins.Designer.Password)
            && once.Verb=="runas" && before==JsonSerializer.Serialize(new{demo,logins}),"one-off login, elevation and no persistence");
        var ask=Starter.Main.BuildOnce(demo,logins,false,3,new(),false);
        Check(ask.ArgumentList.Contains("/WA-") && !ask.ArgumentList.Contains("/N") && !ask.ArgumentList.Contains("/P"),"prompt for new login");
    }
}
