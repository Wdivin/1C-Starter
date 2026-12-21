using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;
using static Starter.UI;

static class ListDetailsChecks
{
    static void Verify(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("OK  "+label);
    }

    static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);

    static void Versions()
    {
        var bits=Combo(["Авто","x64","x86"],"Авто");
        Platform[] samples=[
            new(new(8,5,1,1150),"x64","A"),
            new(new(8,5,1,1343),"x64","B"),
            new(new(8,5,1,1343),"x86","C"),
            new(new(8,5,4,2072),"x64","D"),
            new(new(8,3,27,2214),"x64","E"),
            new(new(8,3,9,12),"x86","F")
        ];
        var picker=new VersionPicker("8.5.1.1343",bits,()=>samples);
        var window=new Window{Title="Версия платформы",Width=550,Height=180,Content=Stack(
            Field("Версия платформы",picker),Field("Разрядность",bits))};
        window.Show();
        var arrow=picker.Children.OfType<ToggleButton>().Single();
        void Open()
        {
            arrow.IsChecked=true;
            Pump();
            Verify(picker.Panel.IsVisible,"version popup opened");
        }
        TreeViewItem[] Nodes(ItemsControl owner)=>owner.Items.Cast<TreeViewItem>().ToArray();
        void Choose(TreeViewItem item)
        {
            ((FrameworkElement)item.Header).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left)
                {RoutedEvent=UIElement.PreviewMouseLeftButtonUpEvent});
            Pump();
            Verify(!picker.Panel.IsVisible && picker.Text==(string)item.Tag,"chosen "+item.Tag);
        }
        Open();
        var roots=Nodes(picker.Tree);
        Verify(roots.Select(r=>r.Tag).SequenceEqual(new[]{"8.5","8.3"}) &&
            Nodes(roots[1]).Select(r=>r.Tag).SequenceEqual(new[]{"8.3.27","8.3.9"}),"version hierarchy and numeric sorting");
        var series=Nodes(roots[0])[1];
        Verify(series.IsExpanded && Nodes(series).Length==2 && Nodes(series)[0].IsSelected,
            "current release expanded, combined architectures");
        TreeChecks.Render(picker.Panel,"version-picker");
        Choose(series);
        var sample=new Base{Version=picker.Text,Bits=bits.Text};
        Verify(Platform.Choose(sample,samples).Release==new Version(8,5,1,1343),"series resolves to latest patch");
        Open();
        var bar=(DockPanel)((DockPanel)picker.Panel.Child).Children[0];
        var filter=bar.Children.OfType<StackPanel>().Single().Children.OfType<RadioButton>().Single(b=>(string)b.Content=="x86");
        filter.IsChecked=true;
        filter.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var sort=bar.Children.OfType<Button>().Single();
        sort.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        roots=Nodes(picker.Tree);
        Verify((string)roots.First().Tag=="8.3" && Nodes(roots[1]).Length==1,"architecture filter and reverse order");
        Choose(Nodes(Nodes(roots[1]).Single()).Single());
        Verify(bits.Text=="x86","architecture applied with release");
        picker.IsEnabled=false;
        picker.IsEnabled=true;
        Open();
        Choose(Nodes(picker.Tree)[0]);
        window.Close();
    }

    static void CachePreview()
    {
        var b=new Base{Name="Торговля · филиал",Remote=true,Server="demo.invalid",Catalog="sales"};
        var id=b.Id;
        var rows=new List<Main.CacheRow>{
            new(new(id,@"C:\Users\Demo\AppData\Local\1C\1cv8\"+id,true),new(1260000000,1024,0),b),
            new(new(id,@"C:\Users\Demo\AppData\Roaming\1C\1cv8\"+id,false),new(353792,512,0),b)
        };
        Exception? failed=null;
        Dispatcher.CurrentDispatcher.InvokeAsync(()=>{
            var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="Очистка кеша");
            try
            {
                dialog.UpdateLayout();
                var body=(DockPanel)((DockPanel)dialog.Content).Children[1];
                var panel=(StackPanel)body.Children.OfType<ScrollViewer>().Single().Content;
                var lines=panel.Children.OfType<Border>().Skip(1).Select(x=>(StackPanel)x.Child).ToArray();
                Verify(lines.Select(x=>x.Children.OfType<TextBox>().Single().Text).SequenceEqual(rows.Select(x=>x.Target.Path)),
                    "full local and roaming paths in the cache dialog");
                DialogChecks.Render(dialog,"cache-preview");
                Verify(ReferenceEquals(((DialogWindow)dialog).CaptionIcon,MenuArt.Source("Очистить кеш…")),"cache caption artwork");
                CheckBox First()=>((DockPanel)((StackPanel)((Border)panel.Children[1]).Child).Children[0]).Children.OfType<CheckBox>().Single();
                First().IsChecked=false;
                var filters=(StackPanel)((StackPanel)body.Children[0]).Children[1];
                var program=(CheckBox)filters.Children[0];
                program.IsChecked=false;program.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Verify(panel.Children.Count==2 && First().IsChecked==true,"only roaming remains");
                program.IsChecked=true;program.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Verify(First().IsChecked==false,"cache choices retained");
            }
            catch(Exception e){failed=e;}
            finally {dialog.Close();}
        },DispatcherPriority.ApplicationIdle);
        var result=Main.ChooseCache(rows,b,null);
        if(failed!=null)throw failed;
        Verify(result==null,"preview cancelled without deleting cache");
    }

    static void Groups()
    {
        var b=new Base{Name="Пример",Group=@"Работа\Клиенты",Folder="example",Favorite=true};
        var data=new Library{Bases=[b],Groups=["Архив","Пустая"]};
        Store.Save(data);
        var window=new Main(data);
        window.Show();Pump();
        Entry Pick(string key)=>window.Bases.Items.Cast<Entry>().Single(r=>r.RowKey==key);
        var favorite=Pick("F:"+b.Id);
        var original=Pick("B:"+b.Id);
        for(int i=0;i<60 && !favorite.Stats.Missing;i++){Thread.Sleep(20);Pump();}
        Pump();
        var row=(ListViewItem)window.Bases.ItemContainerGenerator.ContainerFromItem(favorite);
        Verify(ReferenceEquals(favorite.Stats,original.Stats) && favorite.Stats.Missing && row.FontStyle==FontStyles.Italic,
            "missing 1CD highlighted without file columns on both entries");
        Verify(row.ToolTip?.ToString()?.Contains("1Cv8.1CD")==true,"reason in row tooltip");
        Verify(favorite.Star!=null && favorite.Icon!=null && favorite.Icon!=favorite.Star,"type and star are separate");
        Directory.CreateDirectory(Full(b.Folder));
        File.WriteAllText(Full(@"example\1Cv8.1CD"),"test data");
        window.Search.Text="Пример";
        Pump();
        var updated=Pick("B:"+b.Id).Stats;
        for(int i=0;i<60 && updated.Size=="…";i++){Thread.Sleep(20);Pump();}
        Verify(!updated.Missing && updated.Size==Cache.Format(9),"file detected after refreshing");
        window.Search.Clear();Pump();
        window.ToggleGroup(Pick(@"G:Работа\Клиенты"));
        window.ToggleGroup(Pick("G:Работа"));
        window.ToggleGroup(Pick("Favorites"));
        window.ToggleGroup(Pick("G:Пустая"));
        Verify(!Directory.Exists(Snapshots),"expanding and collapsing do not flood saved snapshots");
        window.Place(Pick("G:Работа"),"Архив");
        window.ExitApplication();
        window=new Main(Store.Read(Store.FileName));
        window.Show();Pump();
        Verify(Pick("Favorites").Closed && Pick("G:Пустая").Closed && Pick(@"G:Архив\Работа").Closed,"collapsed groups survive move and restart");
        window.ToggleGroup(Pick(@"G:Архив\Работа"));
        Verify(Pick(@"G:Архив\Работа\Клиенты").Closed,"nested collapse remembered independently");
        window.ExitApplication();
    }

    public static void Run()
    {
        Updates.Source="";
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        Versions();
        CachePreview();
        Groups();
        app.Shutdown();
    }
}
