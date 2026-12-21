using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Starter;
using static Starter.UI;

static class DialogChecks
{
    internal static Border Frame(Window window)
    {
        window.UpdateLayout();
        if(window is not DialogWindow styled || styled.CaptionIcon==null || WindowChrome.GetWindowChrome(window)==null ||
            window.Template.FindName("Frame",window) is not Border frame)
            throw new Exception("Missing common frame: "+window.Title);
        var close=(Button)window.Template.FindName("CloseButton",window);
        var minimize=(Button)window.Template.FindName("MinButton",window);
        var guide=(Button)window.Template.FindName("HelpButton",window);
        if(close.IsVisible!=styled.CanDismiss || styled.CanDismiss && !close.IsEnabled ||
            minimize.IsVisible!=styled.CanMinimize || guide.IsVisible!=styled.HasGuide)
            throw new Exception("Wrong caption actions: "+window.Title);
        return frame;
    }

    internal static void Render(Window window,string file)=>TreeChecks.Render(Frame(window),file);

    static IEnumerable<T> Elements<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T item)yield return item;
            foreach(var nested in Elements<T>(child))yield return nested;
        }
    }

    public static void Run()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var start=new DialogWindow("Проверка запуска",null){Width=340,Height=200,Content=Label("Проверка")};
        start.Show();
        Frame(start);
        start.Close();
        Console.WriteLine("OK  startup fallback before resources");
        app.Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)};
        GuideWindow.Register();
        void Inspect(Action show,string expected,string file,Action<Window>? validate=null)
        {
            Exception? failure=null;
            bool opened=false;
            app.Dispatcher.InvokeAsync(()=>{
                var w=app.Windows.Cast<Window>().SingleOrDefault();
                try
                {
                    if(w?.Title!=expected)throw new Exception("Wrong dialog: "+w?.Title);
                    opened=true;
                    Render(w,file);
                    validate?.Invoke(w);
                    var caption=(Button)w.Template.FindName("CloseButton",w);
                    ((RoutedCommand)caption.Command).Execute(null,caption);
                    if(w.IsVisible)throw new Exception("Close command did not close the dialog");
                }
                catch(Exception ex){failure=ex;}
                finally {if(w?.IsVisible==true)w.Close();}
            },DispatcherPriority.ApplicationIdle);
            show();
            if(failure!=null)throw failure;
            if(!opened)throw new Exception("No dialog: "+expected);
            Console.WriteLine("OK  "+expected);
        }

        var missing=new Base{Name="Бухгалтерия",Folder=@"C:\Базы 1С\Учебные базы\Бухгалтерия"};
        Inspect(()=>UI.Run(()=>Launch.Build(missing,new Accounts(),false)),"База недоступна","missing-file",w=>{
            if(!Elements<TextBox>(w).Any(t=>t.IsReadOnly && t.Text==Path.Combine(missing.Folder,"1Cv8.1CD")) ||
                !Elements<Button>(w).Any(b=>b.Content as string=="Копировать путь"))
                throw new Exception("Missing file path or copy action");
        });
        Inspect(()=>Tell("Не удалось открыть базу. Проверьте версию платформы и права доступа.",true),"Ошибка","error");
        Inspect(()=>Tell("Настройки сохранены."),"Стартер 1С","information");
        bool accepted=true;
        Inspect(()=>accepted=Ask("Убрать «Бухгалтерия» из списка?\n\nДанные базы останутся на месте.",
            "Убрать из списка","Удаление записи",true),"Удаление записи","confirmation",w=>{
            if(!Elements<Button>(w).Any(b=>b.IsCancel && b.Content as string=="Отмена") ||
                Elements<Button>(w).Any(b=>b.IsDefault))throw new Exception("Unsafe confirmation default");
        });
        if(accepted)throw new Exception("Close approved action");
        Inspect(()=>Tell(string.Join("\n",Enumerable.Repeat(new string('А',150),60)),true),"Ошибка","long-error",w=>{
            if(!Elements<ScrollViewer>(w).Any(s=>s.ScrollableHeight>0) ||
                w.ActualHeight>SystemParameters.WorkArea.Height || !Elements<Button>(w).Any(b=>b.IsDefault && b.IsVisible))
                throw new Exception("Long message clipped");
        });
        Inspect(()=>Dialog("Новая группа",Field("Название",Input("Проверка")),()=>{},"Добавить",420),
            "Новая группа","small-dialog",w=>{
                var button=(Button)w.Template.FindName("HelpButton",w);
                ((RoutedCommand)button.Command).Execute(null,button);
                var help=w.OwnedWindows.OfType<GuideWindow>().Single();
                if(help.Navigation.SelectedItem is not HelpTopic {Title:"Список и группы"})
                    throw new Exception("Wrong caption help");
                help.Close();
            });
        var editable=Combo(["Первый","Второй"],"Своя группа",true);
        var fixedList=Combo(["Окно","Трей"],"Окно");
        var check=Check("Проверка",true);
        Inspect(()=>Dialog("Проверка полей",Stack(editable,fixedList,check),()=>{}),
            "Проверка полей","dialog-fields",w=>{
                if(editable.Template.FindName("PART_EditableTextBox",editable) is not TextBox box || !box.IsVisible ||
                    box.Text!="Своя группа")throw new Exception("Editable text unavailable");
                box.Text="Новый текст";
                if(editable.Text!="Новый текст")throw new Exception("Editable combo lost text");
                fixedList.IsDropDownOpen=true;
                w.UpdateLayout();
                if(!fixedList.IsDropDownOpen)throw new Exception("Drop-down missing");
                fixedList.SelectedIndex=1;
                fixedList.IsDropDownOpen=false;
                if(fixedList.Text!="Трей")throw new Exception("Wrong combo selection");
                var maximize=(Button)w.Template.FindName("MaxButton",w);
                ((RoutedCommand)maximize.Command).Execute(null,maximize);
                if(w.WindowState!=WindowState.Maximized)throw new Exception("Maximize not handled");
                ((RoutedCommand)maximize.Command).Execute(null,maximize);
                if(w.WindowState!=WindowState.Normal)throw new Exception("Restore not handled");
            });
        var fields=Stack(Enumerable.Range(1,35).Select(i=>Field("Поле "+i,Input())).ToArray());
        Inspect(()=>Dialog("Проверка высоты",fields,()=>{}),"Проверка высоты","dialog-height",w=>{
            w.SizeToContent=SizeToContent.Manual;
            w.Width=w.MinWidth;
            w.Height=260;
            w.Dispatcher.Invoke(()=>{},DispatcherPriority.Loaded);
            w.UpdateLayout();
            var apply=Elements<Button>(w).Single(b=>b.IsDefault);
            var bottom=apply.TranslatePoint(new Point(0,apply.ActualHeight),w);
            if(w.ActualHeight>265 || w.ActualWidth>w.MinWidth+2 || bottom.Y>w.ActualHeight || !Elements<ScrollViewer>(w).Any(s=>s.ScrollableHeight>0))
                throw new Exception("Actions not reachable at minimum width");
            Render(w,"narrow-dialog");
        });
        var progress=new DialogWindow("Резервное копирование",null,dismiss:false,guide:false,resize:false){
            Width=490,SizeToContent=SizeToContent.Height,
            Content=WithFooter(Stack(Header("Создание DT · Бухгалтерия"),ProgressTrack()),Btn("Остановить выгрузку…",()=>{}),Label("Прошло 00:01:10"))};
        progress.Show();
        Render(progress,"progress-window");
        progress.Close();
        Console.WriteLine("OK  protected progress caption");
        app.Shutdown();
    }
}
