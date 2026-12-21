using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Starter;

sealed class VersionPicker:DockPanel
{
    readonly TextBox input;
    readonly ComboBox? bits;
    readonly ToggleButton arrow=new(){Width=26,Focusable=false,ToolTip="Выбрать ветку или релиз (F4)"};
    readonly Popup popup=new(){Placement=PlacementMode.Bottom,StaysOpen=false};
    internal readonly TreeView Tree=new(){BorderThickness=new Thickness(0),Padding=new Thickness(4),MaxHeight=286};
    internal readonly Border Panel=new(){Background=Brushes.White,BorderBrush=ColorOf("#98ACBD"),BorderThickness=new Thickness(1)};
    readonly RadioButton[] filters;
    readonly Button sort;
    readonly Func<IEnumerable<Platform>> installed;
    bool descending=true;
    public string Text=>input.Text;

    public VersionPicker(string version,ComboBox? bits=null,Func<IEnumerable<Platform>>? installed=null)
    {
        this.bits=bits;
        List<Platform> clients=[];
        this.installed=installed??(()=>clients);
        if(installed==null)Loaded+=(_,_)=>Guard(async()=>{
            clients=(await PlatformCatalog.LoadAsync()).Clients;
            if(popup.IsOpen)Draw();
        });
        Margin=new Thickness(2);
        MinHeight=26;
        input=Input(version);
        Tree.Resources[SystemColors.HighlightBrushKey]=ColorOf("#FFEF93");
        Tree.Resources[SystemColors.HighlightTextBrushKey]=ColorOf("#202124");
        Tree.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=ColorOf("#FFF5BE");
        Tree.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=ColorOf("#202124");
        input.Margin=new Thickness(0);
        arrow.SetResourceReference(StyleProperty,"VersionArrow");
        System.Windows.Automation.AutomationProperties.SetName(arrow,"Выбрать версию платформы");
        input.ToolTip="Введите версию или выберите уровень из дерева";
        SetDock(arrow,Dock.Right);
        Children.Add(arrow);
        Children.Add(input);
        popup.PlacementTarget=this;
        popup.Child=Panel;
        popup.SetBinding(Popup.IsOpenProperty,new Binding(nameof(ToggleButton.IsChecked)){Source=arrow,Mode=BindingMode.TwoWay});
        sort=Btn("↓",()=>{descending=!descending;Draw();},"Изменить порядок версий");
        sort.Width=28;
        filters=new[]{"Все","x86","x64"}.Select(s=>new RadioButton{Content=s,Margin=new Thickness(7,6,6,6)}).ToArray();
        foreach(var filter in filters)filter.Click+=(_,_)=>Draw();
        var toolbar=new DockPanel{Background=ColorOf("#F3F6F9")};
        SetDock(sort,Dock.Right);
        toolbar.Children.Add(sort);
        toolbar.Children.Add(Row(filters));
        var hint=Label("Выберите ветку, серию или точный релиз.");
        hint.FontSize=12;
        hint.Foreground=ColorOf("#51697D");
        var body=new DockPanel();
        SetDock(toolbar,Dock.Top);
        SetDock(hint,Dock.Bottom);
        body.Children.Add(toolbar);
        body.Children.Add(hint);
        body.Children.Add(Tree);
        Panel.Child=body;
        popup.Opened+=(_,_)=>{
            Panel.Width=Math.Max(ActualWidth,270);
            filters[bits?.Text switch {"x86"=>1,"x64"=>2,_=>0}].IsChecked=true;
            Draw();
            Tree.Focus();
            if(Tree.SelectedItem is TreeViewItem current){current.Focus();current.BringIntoView();}
        };
        popup.Closed+=(_,_)=>arrow.IsChecked=false;
        Unloaded+=(_,_)=>arrow.IsChecked=false;
        IsEnabledChanged+=(_,_)=>{if(!IsEnabled)arrow.IsChecked=false;};
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key is Key.F4 or Key.Down){e.Handled=true;arrow.IsChecked=true;}
        };
        Panel.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            else if(e.Key==Key.Enter && Tree.IsKeyboardFocusWithin && Tree.SelectedItem is TreeViewItem item)
            {e.Handled=true;SelectVersion((string)item.Tag);}
        };
    }

    void Close()
    {
        arrow.IsChecked=false;
        input.Focus();
        input.SelectAll();
    }

    string Filter=>filters[1].IsChecked==true?"x86":filters[2].IsChecked==true?"x64":"Авто";
    void SelectVersion(string value)
    {
        input.Text=value;
        if(bits!=null)bits.SelectedItem=Filter;
        Close();
    }

    void Draw()
    {
        Tree.Items.Clear();
        sort.Content=descending?"↓":"↑";
        string value=Text.Trim();
        var clients=installed().Where(p=>Filter=="Авто" || p.Bits==Filter).ToArray();
        TreeViewItem Node(ItemsControl parent,string number,string note,bool bold=false)
        {
            var name=Label(number);
            name.FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal;
            name.Margin=new Thickness(3,2,6,2);
            var description=Label(note);
            description.Foreground=ColorOf("#637988");
            description.FontSize=12;
            description.Margin=new Thickness(3,2,3,2);
            var line=Row(name,description);
            line.Background=Brushes.Transparent;
            var item=new TreeViewItem{Header=line,Tag=number,IsExpanded=bold || value.StartsWith(number+".",StringComparison.Ordinal)};
            line.PreviewMouseLeftButtonUp+=(_,e)=>{e.Handled=true;SelectVersion(number);};
            parent.Items.Add(item);
            if(number==value)item.IsSelected=true;
            return item;
        }
        IEnumerable<Version> Sorted(IEnumerable<Version> values)=>descending?values.Distinct().OrderDescending():values.Distinct().Order();
        foreach(var branch in Sorted([new Version(8,3),new Version(8,5)]))
        {
            var matches=clients.Where(p=>p.Release.Major==8 && p.Release.Minor==branch.Minor).ToArray();
            var root=Node(Tree,branch.ToString(),matches.Length==0?
                Filter=="Авто"?"не установлена":"нет "+Filter:"последняя в ветке",true);
            foreach(var series in Sorted(matches.Where(p=>p.Release.Build>=0).Select(p=>new Version(8,p.Release.Minor,p.Release.Build))))
            {
                var group=Node(root,series.ToString(),"последняя в серии");
                foreach(var release in Sorted(matches.Where(p=>p.Release.Build==series.Build && p.Release.Revision>=0).Select(p=>p.Release)))
                {
                    var variants=matches.Where(p=>p.Release==release).Select(p=>p.Bits).Distinct().OrderDescending();
                    Node(group,release.ToString(),string.Join(", ",variants));
                }
            }
        }
    }
}
