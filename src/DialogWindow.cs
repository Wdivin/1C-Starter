using System.Windows.Shell;

namespace Starter;

// All secondary windows keep the native window handle, keyboard shortcuts and
// resizing. Only the caption and the client area are drawn by the starter.
public class DialogWindow : Window
{
    public ImageSource CaptionIcon {get;}
    public bool CanDismiss {get;}
    public bool CanMinimize {get;}
    public bool HasGuide {get;}

    internal DialogWindow(string title,Window? owner,string? icon=null,bool dismiss=true,
        bool guide=true,bool minimize=false,bool resize=true)
    {
        Title=title;
        Owner=owner;
        ShowInTaskbar=owner==null || minimize;
        WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        ResizeMode=resize?ResizeMode.CanResize:ResizeMode.NoResize;
        CanDismiss=dismiss;
        CanMinimize=minimize;
        HasGuide=guide;
        CaptionIcon=MenuArt.Source(icon??Artwork(title))??MenuArt.Source("Карточка базы…")!;
        MaxWidth=SystemParameters.WorkArea.Width;
        MaxHeight=SystemParameters.WorkArea.Height;
        // Startup errors can occur before Application.Resources is installed.
        if(TryFindResource("StarterDialog")==null)
            Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)});
        Style=(Style)FindResource("StarterDialog");
        WindowChrome.SetWindowChrome(this,new WindowChrome{
            CaptionHeight=40,GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false,
            ResizeBorderThickness=new Thickness(resize?5:0),CornerRadius=new CornerRadius(0)
        });
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,(_,_)=>Close(),(_,e)=>e.CanExecute=CanDismiss));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand,(_,_)=>WindowState=WindowState.Minimized));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand,(_,_)=>
            WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Help,(_,_)=>Run(()=>GuideWindow.Open(this)),
            (_,e)=>e.CanExecute=HasGuide));
    }

    static string Artwork(string title)=>title switch
    {
        "Карточка базы" or "Настройки" or "Установленные платформы" or "Создать копию базы"=>title+"…",
        "Очистка кеша"=>"Очистить кеш…",
        "Диагностический отчёт"=>"Диагностический отчёт…",
        "Свойства информационной базы"=>"Свойства информационной базы…",
        "Поиск файловых баз" or "Добавление незарегистрированных баз"=>"Найти базы на диске…",
        "Новая группа"=>"Создать группу…",
        "Переместить группу" or "Перемещение баз"=>"Переместить в группу…",
        "Колонки списка баз"=>"Настроить колонки…",
        "Хранилище паролей"=>"Заблокировать пароли",
        "Смена мастер-пароля"=>"Сменить мастер-пароль…",
        "Проверка целостности" or "Проверка изменений"=>"Проверить целостность…",
        "Защита рабочей базы" or "Загрузка данных из DT" or "Загрузка конфигурации из CF"=>"Предупреждение",
        "Восстановление списка баз"=>"Восстановить список…",
        "История и восстановление" or "Восстановление базы"=>"История и восстановление…",
        "Резервная копия" or "Резервное копирование" or "Архиваторы"=>"Резервное копирование…",
        "Создание копии базы"=>"Создать копию базы…",
        "Разовый запуск"=>"Разовый запуск",
        "Версия платформы" or "Конструктор параметров запуска" or "Свой параметр"=>"С параметрами…",
        "Общие списки 1С"=>"Общие списки…",
        _ when title.StartsWith("Расписание")=>"Расписание копий…",
        _ when title.StartsWith("Пользователи ·") || title=="Запуск от имени пользователя"=>"Выбрать пользователя…",
        _ when title.Contains("StartManager") || title.Contains('→')=>"Обмен с 1С",
        _=>"Карточка базы…"
    };
}
