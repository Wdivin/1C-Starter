using System.Collections.Specialized;
using System.Text.Json.Serialization;

namespace Starter;

public sealed class ListCells:GridViewRowPresenter
{
    static readonly Pen separator=LinePen();
    static Pen LinePen()
    {
        var pen=new Pen(ColorOf("#EDF0F3"),1);
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(Columns==null)return;
        // Match the inset of the GridView header presenter.
        double x=2;
        foreach(var col in Columns)
        {
            x+=col.ActualWidth;
            if(x<ActualWidth)dc.DrawLine(separator,new(x-0.5,0),new(x-0.5,ActualHeight));
        }
    }

    int lastLayout;
    protected override Size ArrangeOverride(Size size)
    {
        var result=base.ArrangeOverride(size);
        var hash=new HashCode();
        if(Columns!=null)foreach(var column in Columns)hash.Add(column.ActualWidth);
        int next=hash.ToHashCode();
        if(lastLayout!=next){lastLayout=next;InvalidateVisual();}
        return result;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ColumnMode>))]
enum ColumnMode { Auto, Always, Hidden }

record ColumnChoice(string Key, ColumnMode Mode);

public partial class Main
{
    record ColumnSpec(string Key, GridViewColumn Column, int Minimum, int Weight);
    // Default layout. The user's current order determines which automatic columns fit.
    ColumnSpec[] specs = [];
    ColumnChoice[] layout = [];
    bool arranging;
    int available;
    static string LayoutFile => Path.Combine(Data,"columns.json");

    ColumnChoice[] Defaults() => specs.Select(s=>new ColumnChoice(s.Key,
        s.Column==NameCol ? ColumnMode.Always :
        s.Column==SizeCol || s.Column==ModifiedCol ? ColumnMode.Hidden : ColumnMode.Auto)).ToArray();

    ColumnChoice[] ReadLayout()
    {
        try
        {
            if(File.Exists(LayoutFile) && JsonSerializer.Deserialize<ColumnChoice[]>(File.ReadAllText(LayoutFile)) is {} saved)
            {
                var defaults=Defaults();
                var valid=saved.Where(c=>c!=null && Enum.IsDefined(c.Mode) && defaults.Any(d=>d.Key==c.Key))
                    .Select(c=>c.Key=="Name" ? defaults[0] : c);
                return valid.Concat(defaults).DistinctBy(c=>c.Key).ToArray();
            }
        }
        catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException) { }
        return Defaults();
    }

    void InitColumns()
    {
        specs=[
            new("Name",NameCol,230,6),
            new("Version",VersionCol,114,1),
            new("Config",ConfigCol,164,3),
            new("Release",ReleaseCol,110,1),
            new("Address",AddressCol,210,4),
            new("Note",NoteCol,170,3),
            new("Size",SizeCol,98,1),
            new("Modified",ModifiedCol,149,1)
        ];
        layout=ReadLayout();
        var menu=new ContextMenu();
        var configure=CommandItem("Настроить колонки…");
        configure.Click+=(_,_)=>Run(EditColumns);
        menu.Items.Add(configure);
        Table.ColumnHeaderContextMenu=menu;

        ((INotifyCollectionChanged)Table.Columns).CollectionChanged+=(_,e)=>
        {
            if(arranging || e.Action!=NotifyCollectionChangedAction.Move) return;
            // Leave the slots of hidden columns intact when the user drags a visible header.
            var visible=new Queue<ColumnChoice>(Table.Columns.Select(c=>layout.Single(x=>Spec(x).Column==c)));
            layout=layout.Select(x=>Table.Columns.Contains(Spec(x).Column)?visible.Dequeue():x).ToArray();
            Run(()=>ProfileRecovery.Write(LayoutFile,JsonSerializer.Serialize(layout,Json)));
        };
        // Use the rows' viewport, which already excludes the vertical scrollbar.
        Bases.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>
        {
            if(e.OriginalSource is ScrollViewer viewer && viewer.TemplatedParent==Bases && e.ViewportWidthChange!=0)
                FitColumns(e.ViewportWidth);
        }));
    }

    ColumnSpec Spec(ColumnChoice choice)=>specs.First(s=>s.Key==choice.Key);

    void FitColumns(double viewport, bool force=false)
    {
        int width=(int)Math.Floor(viewport)-2;
        if(width<=0 || (!force && width==available))return;
        available=width;
        var shown=layout.Where(c=>c.Mode!=ColumnMode.Hidden).ToList();
        int total=shown.Sum(c=>Spec(c).Minimum);
        foreach(var choice in layout.Reverse())
        {
            if(total<=width)break;
            if(choice.Mode==ColumnMode.Auto && shown.Remove(choice))total-=Spec(choice).Minimum;
        }

        int weights=shown.Sum(c=>Spec(c).Weight);
        int left=width;
        arranging=true;
        try
        {
            var target=shown.Select(c=>Spec(c).Column).ToArray();
            foreach(var col in Table.Columns.Except(target).ToArray()) Table.Columns.Remove(col);
            for(int i=0;i<shown.Count;i++)
            {
                var s=Spec(shown[i]);
                int size=total>width ? width*s.Minimum/total : s.Minimum+(width-total)*s.Weight/weights;
                if(i==shown.Count-1)size=left;
                left-=size;
                s.Column.Width=size;
                int old=Table.Columns.IndexOf(s.Column);
                if(old<0) Table.Columns.Insert(i,s.Column);
                else if(old!=i) Table.Columns.Move(old,i);
            }
        }
        finally {arranging=false;}
    }

    internal void ApplyColumns(ColumnChoice[] choices)
    {
        ProfileRecovery.Write(LayoutFile,JsonSerializer.Serialize(choices,Json));
        layout=choices;
        FitColumns(available+2,true);
    }
    void EditColumns()
    {
        var draft=layout.ToList();
        var rows=new StackPanel{Background=Brushes.White,Margin=new Thickness(0,6,0,6)};
        void Draw()
        {
            rows.Children.Clear();
            for(int index=0;index<draft.Count;index++)
            {
                int i=index;
                var spec=Spec(draft[i]);
                void Shift(int offset)
                {
                    int j=i+offset;
                    (draft[i],draft[j])=(draft[j],draft[i]);
                    Draw();
                }
                var up=Btn("↑",()=>Shift(-1),"Переместить левее");
                var down=Btn("↓",()=>Shift(1),"Переместить правее");
                up.IsEnabled=i>0;
                down.IsEnabled=i<draft.Count-1;
                var mode=Combo(["Авто","Всегда","Скрыть"],"Авто");
                mode.SelectedIndex=(int)draft[i].Mode;
                mode.IsEnabled=spec.Column!=NameCol;
                mode.SelectionChanged+=(_,_)=>{
                    if(mode.SelectedIndex>=0)draft[i]=draft[i] with {Mode=(ColumnMode)mode.SelectedIndex};
                };
                var controls=Row(up,down);
                DockPanel.SetDock(controls,Dock.Right);
                var row=new DockPanel{Margin=new Thickness(5,3,5,3)};
                row.Children.Add(controls);
                row.Children.Add(Field($"{i+1}.  {spec.Column.Header}",mode,width:160));
                rows.Children.Add(row);
            }
        }
        Draw();
        var reset=Btn("По умолчанию",()=>{draft=Defaults().ToList();Draw();});
        Dialog("Колонки списка баз",Stack(Header("Порядок слева направо"),rows,
            Label("Колонки «Авто» скрываются справа налево в заданном порядке. «Всегда» оставляет колонку на экране.")),
            ()=>ApplyColumns(draft.ToArray()),"Применить",475,extra:reset);
    }
}
