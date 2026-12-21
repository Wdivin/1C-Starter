namespace Starter;

// Only sibling order is significant. Group paths, base IDs and favorite shortcuts use
// separate keys, so the same base can occupy two independent positions.
sealed class TreeLayout
{
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    readonly Dictionary<string,List<Entry>> levels=new(Names);
    readonly Dictionary<string,int> positions=new(Names);
    readonly List<Entry> favorites=[];
    internal IEnumerable<string> Groups=>levels.Keys;
    public static string Parent(string path)
    {
        int index=path.LastIndexOf('\\');
        return index>=0?path[..index]:"";
    }
    public static bool Inside(string path,string group)=>Names.Equals(path,group) ||
        path.StartsWith(group+"\\",StringComparison.OrdinalIgnoreCase);
    public static void Reveal(Library data,string path)=>data.CollapsedGroups.RemoveAll(g=>Inside(path,g));

    public TreeLayout(Library data,IEnumerable<Base>? items=null,bool includeEmpty=true)
    {
        for(int i=0;i<data.TreeOrder.Count;i++)positions.TryAdd(data.TreeOrder[i],i);
        levels[""]=[];
        void AddGroup(string path)
        {
            while(path.Length>0 && levels.TryAdd(path,[]))path=Parent(path);
        }
        if(includeEmpty)foreach(var g in data.Groups)AddGroup(g);
        foreach(var b in items??data.Bases)
        {
            AddGroup(b.Group);
            levels[b.Group].Add(new(b,b.Group,0));
            if(b.Favorite)favorites.Add(new(b,b.Group,0,StarredSection:true));
        }
        foreach(string path in levels.Keys)
            if(path!="")levels[Parent(path)].Add(new(null,path,0));
    }

    public List<Entry> Children(string parent,bool stars=false)
    {
        var entries=stars?favorites:levels.GetValueOrDefault(parent);
        if(entries==null)return [];
        return entries.OrderBy(e=>positions.GetValueOrDefault(e.RowKey,int.MaxValue))
            .ThenBy(e=>e.Item!=null).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void SaveOrder(Library data,IEnumerable<Entry> rows)
    {
        var keys=rows.Select(x=>x.RowKey).Distinct(Names).ToList();
        var touched=keys.ToHashSet(Names);
        data.TreeOrder.RemoveAll(touched.Contains);
        data.TreeOrder.AddRange(keys);
    }

    public static string MoveGroup(Library data,string group,string destination)
    {
        if(group=="" || Inside(destination,group))throw new InvalidOperationException("Группу нельзя переместить внутрь себя.");
        if(Names.Equals(Parent(group),destination))return group;
        var groups=new TreeLayout(data).Groups.ToHashSet(Names);
        if(!groups.Contains(group) || !groups.Contains(destination))throw new InvalidOperationException("Группа больше не существует.");
        var target=(destination==""?"":destination+"\\")+group.Split('\\').Last();
        if(groups.Contains(target))throw new InvalidOperationException("В выбранной группе уже есть подгруппа с таким именем.");
        string Map(string path)=>Inside(path,group)?target+path[group.Length..]:path;
        if(groups.Where(g=>Inside(g,group)).Any(g=>Map(g).Count(c=>c=='\\')>60))
            throw new InvalidOperationException("Слишком глубокая вложенность групп.");
        data.Groups=data.Groups.Select(Map).Append(Parent(group)).Where(g=>g!="").Distinct(Names).ToList();
        foreach(var b in data.Bases)b.Group=Map(b.Group);
        data.TreeOrder=data.TreeOrder.Select(k=>k.StartsWith("G:")?"G:"+Map(k[2..]):k).Distinct(Names).ToList();
        data.CollapsedGroups=data.CollapsedGroups.Select(Map).Distinct(Names).ToList();
        return target;
    }
}

public partial class Main
{
    bool InTree=>tab==0 && string.IsNullOrWhiteSpace(Search.Text);
    Entry? TreeRow=>InTree && !Multiple?Bases.SelectedItem as Entry:null;
    internal ScrollViewer? ListScroll()=>FindScroll(Bases);
    static ScrollViewer? FindScroll(DependencyObject parent)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is ScrollViewer v)return v;
            if(FindScroll(child) is {} nested)return nested;
        }
        return null;
    }

    static bool IsArrow(MouseEventArgs e)=>e.OriginalSource is FrameworkElement {Tag:"TreeArrow"};

    internal void ToggleGroup(Entry row)
    {
        if(row.Item!=null)return;
        Bases.SelectedItem=row;
        var draft=Clone(list);
        if(row.StarHeader)draft.FavoritesCollapsed=!draft.FavoritesCollapsed;
        else if(draft.CollapsedGroups.RemoveAll(g=>g.Equals(row.Group,StringComparison.OrdinalIgnoreCase))==0)
            draft.CollapsedGroups.Add(row.Group);
        Store.Save(draft,historyOnly:true);
        list=draft;
        Refresh(key:row.RowKey,pin:true);
    }

    void StoreTree(Library draft,string key,bool pin=false)
    {
        Store.Save(draft);
        list=draft;
        Refresh(key:key,pin:pin);
        Bases.Focus();
    }

    internal void OrderLevel(int step=0,bool? descending=null,bool inside=false)
    {
        if(TreeRow is not {} row || row.StarHeader && !inside)return;
        var siblings=new TreeLayout(list).Children(inside?row.Group:row.Parent,row.StarredSection);
        if(siblings.Count<2)return;
        if(descending is bool reverse)
        {
            var comparer=StringComparer.CurrentCultureIgnoreCase;
            siblings=(reverse?siblings.OrderByDescending(x=>x.Name,comparer):siblings.OrderBy(x=>x.Name,comparer)).ToList();
        }
        else
        {
            int i=siblings.FindIndex(x=>x.RowKey==row.RowKey),j=i+step;
            if(i<0 || j<0 || j>=siblings.Count)return;
            (siblings[i],siblings[j])=(siblings[j],siblings[i]);
        }
        var draft=Clone(list);
        TreeLayout.SaveOrder(draft,siblings);
        StoreTree(draft,row.RowKey,true);
    }

    void ChooseGroupDestination()
    {
        if(TreeRow is not {Item:null,StarHeader:false} row)return;
        var paths=new TreeLayout(list).Groups.Where(g=>!TreeLayout.Inside(g,row.Group)).Order().ToArray();
        var dest=Combo(paths.Select(g=>g==""?"(корень списка)":g),"");
        dest.SelectedIndex=Array.FindIndex(paths,g=>g.Equals(row.Parent,StringComparison.OrdinalIgnoreCase));
        Dialog("Переместить группу",Stack(Header(row.Group),Field("Куда",dest,width:64)),()=>{
            if(dest.SelectedIndex<0)throw new InvalidDataException("Выберите группу.");
            if(!paths[dest.SelectedIndex].Equals(row.Parent,StringComparison.OrdinalIgnoreCase))
                Place(row,paths[dest.SelectedIndex]);
        },"Переместить",480);
    }

    internal void Place(Entry row,string dest,Entry? anchor=null,bool after=false,bool stars=false)
    {
        if(row.StarHeader || row.RowKey==anchor?.RowKey)return;
        var draft=Clone(list);
        string key=row.RowKey;
        if(row.Item is {} item)
        {
            var b=draft.Bases.Single(x=>x.Id==item.Id);
            if(stars)b.Favorite=true;
            else MoveBase(draft,b.Id,dest);
            key=(stars?"F:":"B:")+b.Id;
        }
        else
        {
            if(stars)return;
            var moved=TreeLayout.MoveGroup(draft,row.Group,dest);
            key="G:"+moved;
        }
        var siblings=new TreeLayout(draft).Children(dest,stars);
        var source=siblings.Single(x=>x.RowKey==key);
        siblings.Remove(source);
        int at=anchor==null?siblings.Count:siblings.FindIndex(x=>x.RowKey==anchor.RowKey);
        if(at<0)return;
        siblings.Insert(at+(after && anchor!=null?1:0),source);
        TreeLayout.SaveOrder(draft,siblings);
        if(stars)draft.FavoritesCollapsed=false;
        else TreeLayout.Reveal(draft,dest);
        StoreTree(draft,key);
    }
}
