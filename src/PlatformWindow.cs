namespace Starter;

public partial class Main
{
    internal void ShowPlatforms()
    {
        var manual=PlatformCatalog.Manual().ToList();
        var clients=new ListView{SelectionMode=SelectionMode.Single};
        var sources=new ListView{SelectionMode=SelectionMode.Single};
        static GridView Columns(params (string Title,string Member,int Width)[] specs)
        {
            var view=new GridView();
            foreach(var (title,member,width) in specs)view.Columns.Add(new GridViewColumn{
                Header=title,Width=width,DisplayMemberBinding=new System.Windows.Data.Binding(member)});
            return view;
        }
        clients.View=Columns(("Релиз","Release",128),("Разрядность","Bits",104),("Клиенты","Clients",100),("Источник","Source",110),("Каталог","Bin",355));
        sources.View=Columns(("Источник","Origin",116),("Путь поиска","Path",460),("Состояние","Status",216));
        var state=Label("");
        var selected=Input();
        selected.IsReadOnly=true;
        selected.ToolTip="Полный путь выбранной строки";
        var window=new Window{Title="Установленные платформы",Owner=this,Width=860,Height=590,
            MinWidth=620,MinHeight=460,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var close=Btn("Закрыть",window.Close);
        close.IsCancel=true;
        var actions=Row();
        var remove=new Button{Content="Убрать из списка",ToolTip="Убрать ручной путь. Файлы 1С останутся на месте."};
        remove.Click+=(_,_)=>{
            if(sources.SelectedItem is not PlatformSource {Manual:true} item)return;
            manual.Remove(item.Path);
            Guard(ScanNow);
        };
        remove.IsEnabled=false;
        async Task ScanNow()
        {
            actions.IsEnabled=false;
            state.Text="Поиск платформ…";
            try
            {
                var paths=manual.ToArray();
                var found=await Task.Run(()=>PlatformCatalog.Scan(paths));
                if(!window.IsVisible)return;
                PlatformCatalog.Apply(paths,found);
                clients.ItemsSource=found.Clients;
                sources.ItemsSource=found.Sources;
                selected.Clear();
                remove.IsEnabled=false;
                state.Text=$"Платформ: {found.Clients.Count}. Ручные пути доступны всем базам.";
            }
            finally {actions.IsEnabled=true;}
        }
        async Task Add(string? path)
        {
            if(path==null)return;
            if(manual.Any(x=>Path.TrimEndingDirectorySeparator(Full(x)).Equals(Path.TrimEndingDirectorySeparator(path),StringComparison.OrdinalIgnoreCase)))
            {state.Text="Этот путь уже добавлен.";return;}
            string relative=Path.GetRelativePath(Root,path);
            manual.Add(relative.StartsWith(@"..\") || relative==".."?path:relative);
            await ScanNow();
        }
        sources.SelectionChanged+=(_,_)=>{
            remove.IsEnabled=sources.SelectedItem is PlatformSource {Manual:true};
            if(sources.SelectedItem is PlatformSource p)selected.Text=p.Path+"   ·   "+p.Status;
        };
        clients.SelectionChanged+=(_,_)=>{
            if(clients.SelectedItem is Platform p)selected.Text=p.PathTo(!p.Thick);
        };
        actions.Children.Add(Btn("+ Каталог",()=>Guard(()=>Add(FolderDialog("Каталог платформ, релиза или bin")))));
        actions.Children.Add(Btn("+ Файл EXE",()=>Guard(()=>Add(FileDialog("Клиент 1С|1cv8.exe;1cv8c.exe")))));
        actions.Children.Add(remove);
        actions.Children.Add(Btn("Обновить",()=>Guard(ScanNow)));
        var grid=new Grid();
        grid.RowDefinitions.Add(new(){Height=new GridLength(1.2,GridUnitType.Star)});
        grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        grid.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        var header=Header("Каталоги и файлы поиска");
        Grid.SetRow(header,1);Grid.SetRow(sources,2);
        grid.Children.Add(clients);grid.Children.Add(header);grid.Children.Add(sources);
        var foot=new DockPanel();
        DockPanel.SetDock(close,Dock.Right);
        foot.Children.Add(close);foot.Children.Add(state);
        var top=Stack(actions,Header("Клиенты 1С 8.3 и 8.5"));
        var bottom=Stack(selected,foot);
        DockPanel.SetDock(top,Dock.Top);DockPanel.SetDock(bottom,Dock.Bottom);
        var body=new DockPanel{Margin=new Thickness(10)};
        body.Children.Add(top);body.Children.Add(bottom);body.Children.Add(grid);
        window.Content=body;
        window.Loaded+=(_,_)=>Guard(ScanNow);
        window.ShowDialog();
    }
}
