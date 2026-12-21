using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Starter;

static class UiSmoke
{
    public static void Run(Main main)
    {
        var app=Application.Current;
        main.Show();
        main.UpdateLayout();
        if(!main.TrayVisible || main.Icon==null)throw new Exception("Missing icon on startup");
        main.WindowState=WindowState.Minimized;
        if(main.IsVisible)throw new Exception("Tray minimize failed");
        main.ShowFromTray();
        if(!main.IsVisible || main.WindowState==WindowState.Minimized || !main.TrayVisible)throw new Exception("Tray restore failed");
        Console.WriteLine("OK  tray minimize and restore");
        void Modal(Action open,string title,Action<Window>? inspect=null)
        {
            bool visited=false;
            Exception? failure=null;
            main.Dispatcher.InvokeAsync(()=>{
                var dialog=app.Windows.Cast<Window>().LastOrDefault(w=>w!=main);
                try
                {
                    if(dialog==null || dialog.Title!=title)throw new Exception("Dialog not found: "+title);
                    visited=true;
                    dialog.UpdateLayout();
                    DialogChecks.Frame(dialog);
                    inspect?.Invoke(dialog);
                    Console.WriteLine($"OK  {title} {dialog.ActualWidth}x{dialog.ActualHeight}");
                }
                catch(Exception ex){failure=ex;}
                finally {dialog?.Close();}
            },DispatcherPriority.ApplicationIdle);
            open();
            if(failure!=null)throw failure;
            if(!visited)throw new Exception("Dialog did not open: "+title);
        }
        MenuItem Find(ItemsControl source,string caption)=>source.Items.OfType<MenuItem>().Single(x=>x.Header.ToString()==caption);
        void InvokeMenu(string caption)=>Find(main.Bases.ContextMenu!,caption).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        void PressHelp(Window owner)
        {
            owner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(owner)!,0,Key.F1)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        }
        PressHelp(main);
        var firstHelp=main.OwnedWindows.OfType<GuideWindow>().Single();
        DialogChecks.Render(firstHelp,"guide-window");
        if(firstHelp.Navigation.SelectedItem is not HelpTopic {Title:"Первые шаги"})throw new Exception("F1 from main");
        firstHelp.Close();
        if(main.Menus.Items.OfType<MenuItem>().Any(x=>!x.HasItems))throw new Exception("Top-level menu with no submenu");
        Find(Find(main.Menus,"Справка"),"Руководство пользователя").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var help=main.OwnedWindows.OfType<GuideWindow>().Single();
        help.Search.Text="chdbfl";
        if(help.Navigation.SelectedItem is not HelpTopic {Title:"Проверка целостности"})throw new Exception("Wrong help topic");
        help.Search.Text="missing-topic-abc";
        if(help.Navigation.Items.Count!=0)throw new Exception("Help filter");
        help.Search.Clear();
        if(help.Navigation.Items.Count!=GuideWindow.Topics.Length)throw new Exception("Help reset");
        help.Close();
        Console.WriteLine("OK  help menu, search, reset");
        Modal(()=>InvokeMenu("Карточка базы…"),"Карточка базы",window=>DialogChecks.Render(window,"base-card"));
        if(!main.Bases.IsKeyboardFocusWithin && (main.IsActive || FocusManager.GetFocusedElement(main)!=main.Bases))
            throw new Exception("List did not regain focus after Ctrl+I");
        Console.WriteLine("OK  list focus after closing the base card");
        Modal(main.ShowPlatforms,"Установленные платформы",window=>DialogChecks.Render(window,"platform-window"));
        Modal(()=>Find(Find(main.Menus,"Сервис"),"Настройки…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),"Настройки",window=>{
            var body=(StackPanel)((ScrollViewer)((DockPanel)window.Content).Children[1]).Content;
            var import=body.Children.OfType<Button>().Single(b=>b.Content is StackPanel row &&
                row.Children.OfType<TextBlock>().Any(t=>t.Text=="Импорт из StartManager…"));
            if(!import.IsEnabled || ((StackPanel)import.Content).Children[0] is not Image)
                throw new Exception("Import command unavailable in Settings");
            DialogChecks.Render(window,"settings");
            if(!body.Children.OfType<CheckBox>().Any(x=>x.Content as string=="Запускать при входе в Windows") ||
                !body.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<ComboBox>()).Any(c=>c.Items.Contains("В трей только при входе в Windows")))
                throw new Exception("Missing startup settings");
            PressHelp(window);
            var topic=window.OwnedWindows.OfType<GuideWindow>().Single();
            if(topic.Navigation.SelectedItem is not HelpTopic current || !current.Matches("Сворачивать после запуска базы"))
                throw new Exception("Settings help must describe automatic minimization");
            topic.Close();
        });
        Modal(Main.ArchiverSettings,"Архиваторы");
        Modal(main.ScheduleOverview,"Расписание копий",window=>{
            DialogChecks.Render(window,"schedule-window");
            PressHelp(window);
            var topic=window.OwnedWindows.OfType<GuideWindow>().Single();
            if(topic.Navigation.SelectedItem is not HelpTopic {Title:"Расписание копий"})throw new Exception("F1 from schedule");
            topic.Close();
            Console.WriteLine("OK  F1 from main and schedule");
        });
        Modal(()=>ScheduleDialog.Edit("Ночная",new ScheduleRule()),"Расписание · Ночная");
        Modal(()=>InvokeMenu("Свойства информационной базы…"),"Свойства информационной базы",window=>{
            DialogChecks.Render(window,"editor-window");
            var body=(DockPanel)((DockPanel)window.Content).Children[1];
            var navigation=body.Children.OfType<ListBox>().Single();
            foreach(var (index,title) in new[]{(0,"Платформы и запуск"),(1,"Первые шаги"),(3,"Резервное копирование"),(4,"Список и группы")})
            {
                navigation.SelectedIndex=index;
                PressHelp(window);
                var topic=window.OwnedWindows.OfType<GuideWindow>().Single();
                if(topic.Navigation.SelectedItem is not HelpTopic selected || selected.Title!=title)
                    throw new Exception("Incorrect editor help for "+index);
                topic.Close();
            }
            Console.WriteLine("OK  contextual editor help");
        });
        var original=File.ReadAllText(Store.FileName);
        Modal(()=>InvokeMenu("Убрать из списка…"),"Защита рабочей базы",window=>{
            var dock=(DockPanel)window.Content;
            var foot=(DockPanel)((Border)dock.Children[0]).Child;
            var buttons=(StackPanel)foot.Children[0];
            var proceed=(Button)buttons.Children[0];
            if(proceed.IsEnabled)throw new Exception("Protection allowed by default");
            var box=((StackPanel)((ScrollViewer)dock.Children[1]).Content).Children.OfType<CheckBox>().Single();
            box.IsChecked=true;
            if(!proceed.IsEnabled)throw new Exception("Cannot give one-time permission");
        });
        Modal(()=>InvokeMenu("Убрать из списка…"),"Защита рабочей базы");
        if(File.ReadAllText(Store.FileName)!=original)throw new Exception("Cancel changed protected record");
        var once=Find(main.Bases.ContextMenu!,"Разовый запуск");
        foreach(var item in once.Items.OfType<MenuItem>())
            Modal(()=>item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),"Разовый запуск");
        var target=new TextBox{Text="/Debug"};
        Modal(()=>Parameters.Edit(target),"Конструктор параметров запуска");
        if(target.Text!="/Debug")throw new Exception("Cancel changed arguments");
        var snapshot=Directory.GetFiles(Paths.Snapshots).First();
        Modal(()=>main.RestorePreview(snapshot),"Восстановление списка баз");
        var baseline=Store.Read(Store.FileName);
        baseline.Bases[1].Name="Торговля";
        var proposal=Paths.Clone(baseline);
        var changed=proposal.Bases[1];
        changed.Name="Торговля · филиал";
        changed.Version="8.5";
        changed.Platform=@"Платформы\8.5\bin\1cv8.exe";
        changed.Processing=@"Обработки\Отчёт.epf";
        changed.Options="/Debug";
        changed.Repository=@"Хранилища\Торговля";
        changed.Favorite=true;
        Modal(()=>ImportReview.Confirm(baseline,proposal),"Проверка изменений",window=>{
            var body=(DockPanel)((DockPanel)window.Content).Children[1];
            var check=body.Children.OfType<StackPanel>().Single().Children.OfType<CheckBox>().Single();
            var table=(Grid)body.Children.OfType<ScrollViewer>().Single().Content;
            if(check.IsChecked!=false || !table.Children.OfType<Border>().Any(c=>(c.Child as TextBlock)?.Text==changed.Platform))
                throw new Exception("Unsafe or incomplete review");
            DialogChecks.Render(window,"review");
        });
        Modal(()=>Find(Find(main.Menus,"Сервис"),"Сменить мастер-пароль…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),
            "Смена мастер-пароля",window=>{
                DialogChecks.Render(window,"password-change");
                PressHelp(window);
                var topic=window.OwnedWindows.OfType<GuideWindow>().Single();
                if(topic.Navigation.SelectedItem is not HelpTopic {Title:"Защита профиля"})throw new Exception("Password help missing");
                topic.Close();
            });
        if(File.ReadAllText(Store.FileName)!=original)throw new Exception("Cancelled review changed profile");
        var demo=Store.Read(Store.FileName).Bases.First();
        Modal(()=>Main.SelectUser(demo,[new UserProfile{Label="Первый"},new UserProfile{Label="Второй"}]),"Запуск от имени пользователя");
        var exchange=new Exchange(new Library(),V8List.Open(Paths.Full("test.v8i")));
        Modal(()=>Main.SelectChanges(exchange,"Обмен с 1С","test.v8i",false,out _),"Обмен с 1С");
        Modal(()=>Main.ChooseIntegrityMode(demo,new IntegrityTarget("1Cv8.1CD","chdbfl.exe","8.5"),2048),"Проверка целостности");
        Modal(()=>main.ConfigureBackup(demo),"Резервная копия");
        Modal(()=>main.ChooseBackup(demo),"История и восстановление");
        var damaged=Paths.Clone(demo);
        damaged.Id=Guid.NewGuid();
        var history=Path.Combine(Paths.Data,"BackupHistory",damaged.Id+".json");
        Paths.Atomic(history,"[null]");
        Modal(()=>main.ChooseBackup(damaged),"История и восстановление",dialog=>{
            var content=(DockPanel)((DockPanel)dialog.Content).Children[1];
            var footer=content.Children.OfType<StackPanel>().Single();
            var text=(TextBlock)footer.Children.OfType<ScrollViewer>().Single().Content;
            if(!text.Text.Contains("Из файла") || File.ReadAllText(history)!="[null]")
                throw new Exception("Missing fallback for damaged history");
        });
        Modal(()=>main.CopySettings(demo,null),"Создать копию базы");
        var entries=main.Bases.Items.Cast<Entry>().Where(x=>x.Item!=null && !x.StarredSection).ToArray();
        main.Bases.SelectedItem=entries[0];
        main.SelectRange(entries[1],false);
        if(main.Picked().Length!=2)throw new Exception("Wrong range");
        main.SetSelection([entries[0].Item!.Id,entries[2].Item!.Id]);
        if(main.Bases.ContextMenu!.Items.OfType<MenuItem>().Any(x=>x.Header.ToString()!.Contains("Убрать из списка")))
            throw new Exception("Bulk removal available");
        Modal(()=>InvokeMenu("Переместить в группу…"),"Перемещение баз");
        Modal(()=>InvokeMenu("Назначить версию…"),"Версия платформы");
        main.MoveMany(main.Picked(),"Групповой тест");
        InvokeMenu("Добавить в избранное");
        var after=Store.Read(Store.FileName);
        if(after.Bases.Count(x=>x.Group=="Групповой тест" && x.Favorite)!=2 ||
            main.Picked().Length!=2 || !Directory.GetFiles(Paths.Snapshots,"*До групповой операции*").Any())
            throw new Exception("Lost selection or pre-operation snapshot");
        Console.WriteLine("OK  batch selection, context actions and snapshots");
        main.ExitApplication();
        app.Shutdown();
    }
}
