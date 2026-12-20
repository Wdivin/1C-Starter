namespace Starter;

enum MatchKind { Missing, SameAddress, Changed, Same }
record SnapshotRow(Base Item,MatchKind Kind,Base? Current);

static class Snapshot
{
    public static List<SnapshotRow> Compare(Library current,Library source)
    {
        var byId=current.Bases.ToDictionary(x=>x.Id);
        var byPath=current.Bases.ToLookup(x=>x.Key,StringComparer.OrdinalIgnoreCase);
        var rows=new List<SnapshotRow>();
        foreach(var item in source.Bases)
        {
            if(byId.TryGetValue(item.Id,out var existing))
                rows.Add(new(item,JsonSerializer.Serialize(existing)==JsonSerializer.Serialize(item)?MatchKind.Same:MatchKind.Changed,existing));
            else if(byPath[item.Key].FirstOrDefault() is {} other)
                rows.Add(new(item,MatchKind.SameAddress,other));
            else rows.Add(new(item,MatchKind.Missing,null));
        }
        return rows.OrderBy(x=>x.Kind).ThenBy(x=>x.Item.Name).ToList();
    }

    public static Library Merge(Library current,Library source,Base[] selected,bool includeAccounts,Action<Vault,Library> unlock)
    {
        var result=Clone(current);
        using var from=new Vault();
        using var to=new Vault();
        bool convert=false;
        if(includeAccounts && selected.Any(x=>x.Cipher!=null))
        {
            if(result.Check=="")
            {
                result.Salt=source.Salt;
                result.Check=source.Check;
            }
            else if(result.Check!=source.Check || result.Salt!=source.Salt)
            {
                convert=true;
                unlock(from,source);
                unlock(to,result);
            }
        }
        foreach(var b in selected)
        {
            var item=Clone(b);
            int at=result.Bases.FindIndex(x=>x.Id==b.Id);
            if(!includeAccounts)
            {
                var existing=at>=0 && string.Equals(result.Bases[at].Key,b.Key,StringComparison.OrdinalIgnoreCase)
                    ?result.Bases[at]:null;
                item.Cipher=existing?.Cipher;
                item.WindowsAuth=existing?.WindowsAuth??false;
                item.PasswordsToEnter=existing?.PasswordsToEnter??PasswordHint.None;
                if(existing!=null)item.Repository=existing.Repository;
            }
            else if(convert && b.Cipher!=null) to.Seal(item,from.Open(b));
            if(at<0)result.Bases.Add(item);
            else result.Bases[at]=item;
        }
        result.Validate();
        return result;
    }
}

public partial class Main
{
    void RestoreList()
    {
        Directory.CreateDirectory(Snapshots);
        var file=FileDialog("Снимок списка стартера|*.json",Snapshots);
        if(file==null)return;
        RestorePreview(file);
    }
    internal void RestorePreview(string file)
    {
        var source=Store.Read(file);
        var rows=Snapshot.Compare(list,source);
        var missing=rows.Count(x=>x.Kind==MatchKind.Missing);
        var count=Header("");
        var filter=Input();
        var include=Check("Восстановить также сохранённые данные входа",true);
        var panel=Stack();
        var marked=new Dictionary<SnapshotRow,CheckBox>();
        var full=Check("Заменить весь список, включая группы и избранное");
        void UpdateCount()
        {
            bool replace=full.IsChecked==true;
            panel.IsEnabled=include.IsEnabled=!replace;
            count.Text=replace?$"Весь список из снимка · {source.Bases.Count} баз":
                $"Отмечено: {marked.Count(x=>x.Value.IsChecked==true)} из {rows.Count}     Отсутствуют: {missing}";
        }
        foreach(var row in rows)
        {
            var b=row.Item;
            string state=row.Kind switch
            {
                MatchKind.Missing=>"Нет в списке",
                MatchKind.Changed=>"Отличается",
                MatchKind.SameAddress=>"Другой ID",
                _=>"Совпадает"
            };
            var box=Check((b.Favorite?"★  ":"")+b.Name,row.Kind==MatchKind.Missing);
            box.IsEnabled=row.Kind!=MatchKind.Same;
            box.ToolTip=string.Join("\n",new[]{b.Group,b.Address,"Версия "+b.Version,
                row.Current is {} other?$"Сейчас: {other.Name}  ·  {other.Address}":""});
            box.Click+=(_,_)=>UpdateCount();
            marked[row]=box;
            var label=Label(state);
            label.Width=110;
            if(row.Kind==MatchKind.Missing)label.Foreground=ColorOf("#197344");
            var line=new DockPanel();
            DockPanel.SetDock(label,Dock.Right);
            line.Children.Add(label);
            line.Children.Add(box);
            panel.Children.Add(line);
        }
        filter.TextChanged+=(_,_)=>{
            for(int i=0;i<rows.Count;i++)
            {
                var item=rows[i].Item;
                panel.Children[i].Visibility=(item.Name+" "+item.Group+" "+item.Address).Contains(filter.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)
                    ?Visibility.Visible:Visibility.Collapsed;
            }
        };
        var reset=Btn("Только отсутствующие",()=>{
            full.IsChecked=false;
            foreach(var pair in marked)pair.Value.IsChecked=pair.Key.Kind==MatchKind.Missing;
            UpdateCount();
        });
        var clear=Btn("Снять отметки",()=>{
            full.IsChecked=false;
            foreach(var box in marked.Values)box.IsChecked=false;
            UpdateCount();
        });
        full.Click+=(_,_)=>UpdateCount();
        UpdateCount();
        var body=new DockPanel();
        var top=Stack(Label(Path.GetFileName(file)),Field("Поиск",filter,width:70),Row(reset,clear),count);
        var bottom=Stack(Label("«Другой ID» добавит отдельную запись для уже известного подключения."),include,full);
        DockPanel.SetDock(top,Dock.Top);
        DockPanel.SetDock(bottom,Dock.Bottom);
        body.Children.Add(top);
        body.Children.Add(bottom);
        body.Children.Add(new ScrollViewer{Background=Brushes.White,Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});

        Library? result=null;
        if(!Dialog("Восстановление списка баз",body,()=>{
            var chosen=marked.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
            bool replace=full.IsChecked==true;
            if(!replace && chosen.Length==0)throw new InvalidOperationException("Отметьте базы для восстановления.");
            int changes=chosen.Count(x=>x.Kind==MatchKind.Changed);
            string what=replace?$"Полностью заменить текущий список ({list.Bases.Count}) снимком ({rows.Count})?":
                $"Добавить записей: {chosen.Length-changes}. Заменить существующих: {changes}.\nОстальные записи сохранятся. Продолжить?";
            if(!Ask(what+"\nПеред восстановлением будет создана копия списка.","Восстановить","Восстановление списка",replace))
                throw new OperationCanceledException();
            result=replace?source:Snapshot.Merge(list,source,chosen.Select(x=>x.Item).ToArray(),include.IsChecked==true,(key,library)=>{
                Tell(library==source?"Введите мастер-пароль снимка для переноса учётных записей.":"Введите мастер-пароль текущего списка для повторного шифрования.");
                Unlock(key,library);
            });
            if(!Protection.AllowChanges(list,result))throw new OperationCanceledException();
            Store.Save(result,true);
        },"Восстановить",650,540))return;
        vault.Dispose();
        list=result!;
        closed.Clear();tab=0;Search.Clear();Branch.SelectedIndex=0;Refresh();
    }
}
