using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class TreeChecks
{
    static void Check(bool ok,string what)
    {
        if(!ok)throw new InvalidOperationException(what);
        Console.WriteLine("OK  "+what);
    }
    static IEnumerable<T> Elements<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T t)yield return t;
            foreach(var item in Elements<T>(child))yield return item;
        }
    }
    internal static void Render(FrameworkElement view,string name)
    {
        view.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        var frame=new DrawingVisual();
        using(var dc=frame.RenderOpen())
        {
            var bounds=new Rect(0,0,view.ActualWidth,view.ActualHeight);
            dc.DrawRectangle(Window.GetWindow(view)?.Background??Brushes.White,null,bounds);
            dc.DrawRectangle(new VisualBrush(view){Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top,
                ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds},null,bounds);
        }
        image.Render(frame);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(Path.Combine(AppContext.BaseDirectory,name+".png"));
        encoder.Save(file);
    }

    static void CheckIcons(ItemsControl container)
    {
        foreach(var command in container.Items.OfType<MenuItem>())
        {
            if(command.Icon is not Image {Source:DrawingImage {IsFrozen:true}})
                throw new Exception("Missing artwork for "+command.Header);
            CheckIcons(command);
        }
    }

    static void CaptureMenu(MenuItem menu,string file)
    {
        // Allow the native submenu animation to finish before rendering its popup.
        if(menu.Role==MenuItemRole.SubmenuHeader)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        var child=menu.Items.OfType<MenuItem>().First();
        if(PresentationSource.FromVisual(child)?.RootVisual is not FrameworkElement root)
            throw new Exception("Menu did not open: "+menu.Header);
        Render(root,file);
    }
    public static void Run()
    {
        Updates.Source="";
        Schedules.TestDirectory=Full("schedule");
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var data=new Library{Groups=["Клиенты","Клиенты\\Архив","Клиенты\\Рабочие","Клиенты\\Рабочие\\Филиалы","Прочие"]};
        Base Add(string name,string group,bool star=false)
        {
            var b=new Base{Name=name,Group=group,Favorite=star,Remote=true,Server="test",Catalog="sample"+data.Bases.Count,
                Version=data.Bases.Count%2==0?"8.3":"8.5",Config="Управление торговлей",Release="11.5",Description="Пример"};
            data.Bases.Add(b);
            return b;
        }
        const string path="Клиенты\\Рабочие";
        var first=Add("Север · продажи",path,true);
        first.Kind=BaseKind.Production;
        var second=Add("Бухгалтерия",path);
        second.Remote=false;second.Folder=@"Базы\Недостающая";
        second.Config="Бухгалтерия предприятия";second.Release="3.0";
        var store=Add("Розничный магазин",path+"\\Филиалы");
        store.Config="Розница";store.Release="3.0";
        var warehouse=Add("Склад",path,true);
        warehouse.Kind=BaseKind.Test;
        warehouse.Remote=false;warehouse.Folder=@"Базы\Склад";
        Directory.CreateDirectory(Full(warehouse.Folder));
        File.WriteAllText(Path.Combine(Full(warehouse.Folder),"1Cv8.1CD"),"preview fixture");
        warehouse.Config="Управление нашей фирмой";warehouse.Release="3.0";
        for(int i=0;i<38;i++)
        {
            Add("Проект "+(i+1).ToString("D2"),"Клиенты\\Архив");
            Add("Договор "+(i+1).ToString("D2"),"Прочие");
        }
        Store.Save(data);
        var main=new Main(data){Width=1020,Height=560};
        main.Show();
        void Layout(){main.UpdateLayout();main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);}
        Layout();
        var list=main.Bases;
        foreach(var top in main.Menus.Items.OfType<MenuItem>())CheckIcons(top);
        CheckIcons(main.Table.ColumnHeaderContextMenu);
        Check(main.Tools.Children.OfType<Button>().All(b=>b.Content is Image {Source:DrawingImage}) &&
            main.Side.Children.OfType<Button>().All(b=>b.Content is StackPanel panel && panel.Children[0] is Image {Source:DrawingImage}),
            "consistent toolbar and side button icons");
        Check(MenuArt.Source("Unknown command")==null,"no placeholder for unassigned commands");
        var help=main.Menus.Items.OfType<MenuItem>().Single(i=>i.Header as string=="Справка");
        var commands=main.Menus.Items.OfType<MenuItem>().SelectMany(m=>m.Items.OfType<MenuItem>()).ToList();
        Check(help.Items.Contains(commands.Single(i=>i.Header as string=="Проверить обновления…")) &&
            !commands.Any(i=>i.Header as string=="Импорт из StartManager…"),"update under help, import removed from top menus");
        foreach(var item in main.RebuildTray().Items.OfType<System.Windows.Forms.ToolStripMenuItem>())
            if(item.Image==null || item.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().Any(x=>x.Image==null))
                throw new Exception("Tray icon missing: "+item.Text);
        Check(main.RebuildTray().Items[0].Image!=null,"tray menu refresh with icons");
        Entry[] Rows()=>list.Items.Cast<Entry>().ToArray();
        Entry Group(string name)=>Rows().Single(r=>r.Item==null && r.Group==name);
        Entry Original(Base b)=>Rows().Single(r=>r.Item?.Id==b.Id && !r.StarredSection);
        ListViewItem Container(Entry row)=>(ListViewItem)list.ItemContainerGenerator.ContainerFromItem(row);
        void Arrow(Entry row)
        {
            var icon=Elements<Border>(Container(row)).Single(e=>e.Tag as string=="TreeArrow");
            icon.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=Mouse.PreviewMouseDownEvent});
            Layout();
        }
        Check(Rows()[0].StarHeader && Rows().Count(r=>r.Item?.Id==first.Id)==2 &&
            Original(first).Weight==FontWeights.Bold,"favorite shortcut and bold original");
        Arrow(Rows()[0]);
        Check(Rows()[0].Closed && Rows().Count(r=>r.Item?.Id==first.Id)==1,"collapse favorites independently");
        Arrow(Rows()[0]);
        var star=Rows().Single(e=>e.StarredSection && e.Item?.Id==first.Id);
        list.SelectedItem=star;
        main.OrderLevel(1);
        Layout();
        Check(Rows()[2].Item?.Id==first.Id && Original(first).Group==path,"independent favorite order");
        var favoriteTab=(Button)main.Tabs.Children[1];
        favoriteTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Rows().Length==2 && Rows()[1].Item?.Id==first.Id,"favorite tab follows manual order");
        ((Button)main.Tabs.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout();
        main.SetSelection(data.Bases.Select(b=>b.Id));
        CheckIcons(list.ContextMenu!);
        Check(main.Picked().Length==data.Bases.Count && list.SelectedItems.Count==data.Bases.Count,"select all counts each base once");
        list.UnselectAll();
        var scroll=main.ListScroll()!;
        scroll.ScrollToVerticalOffset(list.Items.IndexOf(Group(path))-6);
        Layout();
        double Y()=>Container(Group(path)).TranslatePoint(new Point(0,0),list).Y;
        double y=Y();
        for(int i=0;i<4;i++)
        {
            Arrow(Group(path));
            double pos=Y();
            Check(Group(path).Closed==(i%2==0) && ReferenceEquals(list.SelectedItem,Group(path)) && Math.Abs(pos-y)<1,
                $"one-click arrow, selected group anchored at {pos} (was {y})");
        }
        CheckIcons(list.ContextMenu!);
        list.SelectedItem=Original(first);
        CheckIcons(list.ContextMenu!);
        main.OrderLevel(-1);
        Layout();
        Check(list.Items.IndexOf(Original(first))<list.Items.IndexOf(Original(second)),"sibling base moved up");
        list.SelectedItem=Group(path);
        main.OrderLevel(descending:true,inside:true);
        var read=Store.Read(Store.FileName);
        var names=new TreeLayout(read).Children(path).Select(x=>x.Name).ToList();
        Check(names.SequenceEqual(names.OrderDescending(StringComparer.CurrentCultureIgnoreCase)),"nested sort persisted");
        main.Place(Group(path),"Прочие");
        Layout();
        var moved=Store.Read(Store.FileName);
        Check(moved.Bases.Any(b=>b.Group=="Прочие\\Рабочие\\Филиалы") &&
            new TreeLayout(moved).Children("Прочие\\Рабочие").Select(x=>x.Name).SequenceEqual(names),"move group with ordered subtree");
        try {TreeLayout.MoveGroup(moved,"Прочие","Прочие\\Рабочие");throw new Exception("Cycle accepted");}
        catch(InvalidOperationException){}
        main.Place(Group("Прочие\\Рабочие"),"Клиенты",Group("Клиенты\\Архив"));
        main.Place(Original(second),path,Original(first),true);
        Check(list.Items.IndexOf(Original(second))==list.Items.IndexOf(Original(first))+1 &&
            list.Items.IndexOf(Group(path))<list.Items.IndexOf(Group("Клиенты\\Архив")),"drop before group and after base");
        var reloaded=new TreeLayout(Store.Read(Store.FileName));
        var order=reloaded.Children(path);
        Check(order.FindIndex(r=>r.Item?.Id==second.Id)==order.FindIndex(r=>r.Item?.Id==first.Id)+1 &&
            reloaded.Children("Клиенты").First().Group==path,"saved row and group order");
        main.Search.Text=first.Name;
        Check(Rows().Length==1,"search excludes duplicate shortcuts");
        main.Search.Clear();
        Layout();
        main.ToggleGroup(Group("Клиенты\\Архив"));
        main.ToggleGroup(Group("Прочие"));
        list.SelectedItem=Original(first);
        scroll.ScrollToHome();
        Layout();
        for(int i=0;i<60 && (Original(second).Stats.Size=="…" || Original(warehouse).Stats.Size=="…");i++)
        {
            Thread.Sleep(20);
            Layout();
        }
        Check(Original(second).Stats.Missing && !Original(warehouse).Stats.Missing,"missing and available file rows");
        Render((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)main.Content),"tree-preview");
        var popup=list.ContextMenu!;
        popup.PlacementTarget=list;
        popup.Placement=System.Windows.Controls.Primitives.PlacementMode.Center;
        popup.IsOpen=true;
        Layout();
        Render(popup,"menu-preview");
        popup.IsOpen=false;
        foreach(var title in new[]{"Сервис","Справка","Базы","Список баз","Сервис"})
        {
            var menu=main.Menus.Items.OfType<MenuItem>().Single(x=>x.Header.ToString()==title);
            menu.IsSubmenuOpen=true;
            Layout();
            Check(menu.IsSubmenuOpen && menu.HasItems,"switch to "+title);
            CaptureMenu(menu,title switch{"Сервис"=>"service","Справка"=>"help","Базы"=>"bases",_=>"lists"});
            if(title=="Список баз")
            {
                var exchange=menu.Items.OfType<MenuItem>().Single(i=>i.Header as string=="Обмен с 1С");
                exchange.IsSubmenuOpen=true;
                Layout();
                CaptureMenu(exchange,"exchange");
                exchange.IsSubmenuOpen=false;
            }
            menu.IsSubmenuOpen=false;
        }
        main.ApplyColumns([new("Name",ColumnMode.Always),new("Version",ColumnMode.Always),new("Size",ColumnMode.Auto),
            new("Modified",ColumnMode.Auto),new("Note",ColumnMode.Auto)]);
        main.Width=850;Layout();
        Check(main.Table.Columns.SequenceEqual(new[]{main.NameCol,main.VersionCol,main.SizeCol,main.ModifiedCol}),"comment hides first");
        main.Width=750;Layout();
        Check(main.Table.Columns.SequenceEqual(new[]{main.NameCol,main.VersionCol,main.SizeCol}),"date hides before size");
        main.Dispatcher.InvokeAsync(()=>{
            var notice=main.OwnedWindows.OfType<Window>().Single();
            Render((FrameworkElement)notice.Content,"notice-preview");
            notice.Close();
        },DispatcherPriority.ApplicationIdle);
        Check(!UI.Ask("Убрать «Север · продажи» из списка?\n\nДанные базы останутся на месте.",
            "Убрать из списка","Удаление записи",true,main),"closing confirmation cancels operation");
        main.ExitApplication();
        app.Shutdown();
    }
}
