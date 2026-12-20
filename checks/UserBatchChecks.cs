using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Starter;
using static Starter.Paths;

static class UserBatchChecks
{
    static void Check(bool condition,string what)
    {
        if(!condition)throw new Exception(what);
        Console.WriteLine("OK  "+what);
    }

    static IEnumerable<T> Controls<T>(DependencyObject parent)
    {
        foreach(var obj in LogicalTreeHelper.GetChildren(parent))
        {
            if(obj is T element)yield return element;
            if(obj is DependencyObject child)
                foreach(var nested in Controls<T>(child))yield return nested;
        }
    }

    public static Base WindowsServerProfile(Base item)
    {
        var list=new Library{Bases=[item]};
        using var vault=new Vault();
        var editor=new UserEditor(item,vault.Open(item));
        var windows=Controls<CheckBox>(editor.View).Single();
        windows.IsChecked=true;
        windows.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        editor.Apply(item,list,vault);
        var restored=StoreRoundTrip(list).Bases.Single();
        var accounts=vault.Open(restored);
        var reopened=new UserEditor(restored,accounts);
        Check(restored.WindowsAuth && restored.Cipher==null && accounts.Windows &&
            Controls<CheckBox>(reopened.View).Single().IsChecked==true &&
            Controls<PasswordBox>(reopened.View).Take(2).All(x=>!x.IsEnabled),
            "Windows authentication survives closing and reopening the profile");
        foreach(bool designer in new[]{false,true})
        {
            var args=Launch.Build(restored,accounts,designer).ArgumentList;
            Check(args.SequenceEqual(new[]{designer?"DESIGNER":"ENTERPRISE","/S",item.Address,"/WA+"}),
                "server "+args[0]+" uses Windows authentication without explicit credentials");
        }
        return restored;
    }

    public static void Run(Library sample)
    {
        WindowsServerProfile(new Base{Name="Server",Remote=true,Server="test",Catalog="demo",Platform=Full("1cv8.exe")});
        var data=new Library();
        var b=Clone(sample.Bases.First());
        data.Bases.Add(b);
        b.Platform=Full("1cv8.exe");
        b.Repository="repo";
        b.Kind=BaseKind.Production;
        using var vault=new Vault();
        vault.Unlock(data,"profile-test");
        var old=JsonSerializer.Deserialize<Accounts>("""
            {"Enterprise":{"Name":"old-business","Password":"before"},"Designer":{"Name":"old-designer","Password":"prior"},"Repository":{"Name":"old-storage","Password":"original"}}
            """)!;
        vault.Seal(b,old);
        var accounts=vault.Open(b);
        Check(accounts.Profiles().Count==1 && accounts.Designer.Name=="old-designer","0.5.2 profile as primary");
        var editor=new UserEditor(b,accounts);
        var view=editor.View;
        void Click(string text)=>Controls<Button>(view).First(x=>x.Content.ToString()==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("+");
        var fields=Controls<TextBox>(view).ToArray();
        var secrets=Controls<PasswordBox>(view).ToArray();
        fields[0].Text="Second profile";
        fields[1].Text="second login";
        fields[2].Text="second designer";
        fields[4].Text="second storage";
        secrets[0].Password="second-client-key";
        secrets[1].Password="second-designer-key";
        secrets[2].Password="second-storage-key";
        var picker=Controls<ComboBox>(view).Single();
        picker.SelectedIndex=0;
        Check(fields[1].Text=="old-business" && secrets[2].Password=="original","user editor restored previous credentials");
        picker.SelectedIndex=1;
        Check(fields[1].Text=="second login" && secrets[1].Password=="second-designer-key","unsaved changes retained when switching");
        editor.Apply(b,data,vault);
        var reopened=StoreRoundTrip(data);
        var loaded=vault.Open(reopened.Bases[0]);
        Check(loaded.Others.Count==1 && loaded.Enterprise.Name=="old-business" && loaded.Others[0].Label=="Second profile",
            "two profiles roundtrip, unchanged default");
        var saved=b.Cipher;
        var enterprise=Accounts.StartAs(b,loaded.Others[0],false).ArgumentList;
        var designer=Accounts.StartAs(b,loaded.Others[0],true).ArgumentList;
        Check(enterprise.Contains("second login") && enterprise.Contains("second-client-key") &&
            !enterprise.Contains("second-designer-key") && !enterprise.Contains("second-storage-key") &&
            designer.Contains("second designer") && designer.Contains("second-designer-key") &&
            designer.Contains("second-storage-key") && !designer.Contains("second-client-key") &&
            !designer.Contains("prior") && saved==b.Cipher,"one-off profile routes mode and repository separately");
        var windows=Accounts.StartAs(b,new UserProfile{Windows=true},false).ArgumentList;
        Check(windows.Contains("/WA+") && !windows.Contains("/P") && !windows.Contains("/N"),"Windows profile isolated");
        Click("Сделать основным");
        editor.Apply(b,data,vault);
        loaded=vault.Open(StoreRoundTrip(data).Bases.Single());
        Check(loaded.Designer.Name=="second designer" && loaded.Others.Single().Designer.Name=="old-designer","change primary, preserve previous");
        var restored=new Library();
        using var target=new Vault();
        target.Unlock(restored,"different-pass");
        restored=Snapshot.Merge(restored,data,[b],true,(key,which)=>key.Unlock(which,which==data?"profile-test":"different-pass"));
        Check(target.Open(restored.Bases.Single()).Others.Single().Repository.Name=="old-storage","restore all users to a different vault");

        var pinned=new Base{Name="Pinned",Folder="pin",Version="8.3",Platform=Full("1cv8.exe")};
        var skip=new Base{Name="Outside",Folder="outside",Version="8.3"};
        data.Bases.AddRange([pinned,skip]);
        b.Platform="";
        var draft=Main.BatchDraft(data,[b,pinned],(_,item)=>Main.AssignVersion(item,"8.5.1.1150",false));
        Check(draft.Bases[0].Version=="8.5.1.1150" && draft.Bases[0].Cipher==b.Cipher &&
            draft.Bases[0].Kind==BaseKind.Production && draft.Bases[1].Platform==pinned.Platform && draft.Bases[1].Version=="8.3" &&
            draft.Bases[2].Version=="8.3" && b.Version!="8.5.1.1150","scoped version change, preserve explicit EXE and protected data");
        try{Main.BatchDraft(data,[b,pinned],(_,x)=>Main.AssignVersion(x,"7.7",true));throw new Exception("bad version accepted");}
        catch(InvalidDataException){}
        Check(pinned.Platform!="" && pinned.Version=="8.3","invalid batch leaves source intact");
        var ids=new HashSet<Guid>{b.Id,pinned.Id};
        var targets=data.Bases.SelectMany(item=>new[]{true,false}.Select(local=>new Cache.Target(item.Id,"demo",local))).ToArray();
        var matches=targets.Where(x=>Cache.Matches(x,ids,false,true)).ToArray();
        Check(matches.Length==2 && matches.All(t=>!t.Local && t.Id!=skip.Id),"cache restricted to selected IDs and type");
    }

    static Library StoreRoundTrip(Library data)
    {
        string file=Full("profile-check.json");
        Atomic(file,JsonSerializer.Serialize(data,Json));
        var raw=File.ReadAllText(file);
        Check(!raw.Contains("old-business") && !raw.Contains("Second profile") && !raw.Contains("second login") &&
            !raw.Contains("second-client-key") && !raw.Contains("old-storage"),"no profile labels, logins or passwords in plaintext");
        return Store.Read(file);
    }
}
