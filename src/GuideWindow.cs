using System.Windows.Documents;

namespace Starter;

sealed record HelpTopic(string Title,string Text)
{
    public override string ToString()=>Title;
    public bool Matches(string query)=>query.Split(' ',StringSplitOptions.RemoveEmptyEntries)
        .All(word=>Title.Contains(word,StringComparison.OrdinalIgnoreCase) ||
                   Text.Contains(word,StringComparison.OrdinalIgnoreCase));
}

sealed class GuideWindow : Window
{
    static readonly Lazy<HelpTopic[]> contents=new(ReadGuide);
    internal static HelpTopic[] Topics=>contents.Value;
    static HelpTopic[] ReadGuide()
    {
        using var stream=typeof(GuideWindow).Assembly.GetManifestResourceStream("Starter.Guide")
            ??throw new InvalidDataException("Руководство не найдено в сборке.");
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n","\n").Split("\n## ").Skip(1).Select(section=>{
            var parts=section.Split('\n',2);
            return new HelpTopic(parts[0].Trim(),parts[1].Trim());
        }).ToArray();
    }

    static string Hint(Window owner)=>owner.Title switch
    {
        "Свойства информационной базы"=>owner.Tag as string??"Платформы",
        "Новая группа" or "Переместить группу" or "Добавление незарегистрированных баз" or "Поиск файловых баз"=>"Список и группы",
        "Хранилище паролей"=>"Пользователи",
        "Проверка изменений" or "Фоновый запуск" or "Смена мастер-пароля" or "Восстановление истории"=>"Защита профиля",
        var title when title.StartsWith("Пользователи ·",StringComparison.Ordinal)=>"Пользователи",
        var title when title.StartsWith("Расписание",StringComparison.Ordinal)=>"Расписание",
        "История и восстановление" or "Создать копию базы" or "Загрузка конфигурации из CF" or "Загрузка данных из DT"=>"Копия базы",
        "Резервная копия" or "Резервное копирование" or "Остановка выгрузки"=>"Резервное",
        "Архиваторы"=>"Архиваторы",
        "Очистка кеша"=>"Очистка",
        "Карточка базы"=>"Карточка",
        "Установленные платформы"=>"Платформы",
        "Проверка целостности"=>"Проверка целостности",
        "Защита рабочей базы"=>"Рабочие",
        "Восстановление списка баз"=>"Снимки",
        "Колонки списка баз"=>"Окно",
        "Запуск от имени пользователя" or "Разовый запуск"=>"Пользователи",
        "Свой параметр" or "Конструктор параметров запуска"=>"Параметры запуска",
        "Версия платформы" or "Перемещение баз"=>"Действия",
        "Настройки"=>"Настройки запуска",
        var title when title.Contains("StartManager") || title.Contains('→') || title.Contains("Общие списки")=>"Обмен",
        _=>"Первые шаги"
    };

    internal static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Window),Keyboard.PreviewKeyDownEvent,new KeyEventHandler((sender,e)=>{
            if(e.Key!=Key.F1 || Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            if(sender is Window owner && owner is not GuideWindow)UI.Run(()=>Open(owner));
        }));
    }

    internal static void Open(Window owner)
    {
        var open=owner.OwnedWindows.OfType<GuideWindow>().FirstOrDefault();
        if(open==null)new GuideWindow(owner).Show();
        else
        {
            if(owner.Title=="Свойства информационной базы")open.SelectHint(owner);
            if(open.WindowState==WindowState.Minimized)open.WindowState=WindowState.Normal;
            open.Activate();
        }
    }

    internal readonly TextBox Search=Input();
    internal readonly ListBox Navigation=new(){Width=243,Margin=new Thickness(0,0,10,0)};
    internal readonly RichTextBox Article=new(){IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        Background=Brushes.White,BorderBrush=ColorOf("#B8BEC2"),Padding=new Thickness(15,10,15,10)};

    public GuideWindow(Window owner)
    {
        Owner=owner;
        Title="Справка · Стартер 1С "+Updates.Current.ToString(3);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Min(900,SystemParameters.WorkArea.Width-20);
        Height=Math.Min(655,SystemParameters.WorkArea.Height-20);
        MinWidth=580; MinHeight=360;
        Background=ColorOf("#F1F1F1");
        FontFamily=new FontFamily("Segoe UI"); FontSize=13;
        var top=Field("Поиск по справке",Search,Btn("Очистить",Search.Clear),130);
        top.Margin=new Thickness(0,0,0,8);
        var close=Btn("Закрыть",Close);
        close.MinWidth=95;
        var foot=new DockPanel{Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(close,Dock.Right);
        foot.Children.Add(close);
        foot.Children.Add(Label("Ctrl+F — поиск     Esc — закрыть"));
        var layout=new DockPanel{Margin=new Thickness(12)};
        DockPanel.SetDock(top,Dock.Top);
        DockPanel.SetDock(foot,Dock.Bottom);
        layout.Children.Add(top);layout.Children.Add(foot);
        layout.Children.Add(Navigation);layout.Children.Add(Article);
        Content=layout;

        Navigation.SelectionChanged+=(_,_)=>Display();
        Search.TextChanged+=(_,_)=>Filter();
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            else if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
            {e.Handled=true;Search.Focus();Search.SelectAll();}
            else if(Search.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Enter)
            {e.Handled=true;Navigation.Focus();}
        };
        Filter();
        SelectHint(owner);
        Loaded+=(_,_)=>Search.Focus();
    }

    void SelectHint(Window owner)
    {
        Search.Clear();
        var hint=Hint(owner);
        Navigation.SelectedItem=Topics.FirstOrDefault(x=>x.Title.StartsWith(hint,StringComparison.Ordinal))??Topics[0];
        Navigation.ScrollIntoView(Navigation.SelectedItem);
    }

    void Filter()
    {
        Navigation.ItemsSource=Topics.Where(t=>t.Matches(Search.Text.Trim())).ToArray();
        if(Navigation.Items.Count>0)Navigation.SelectedIndex=0;
        else Display();
    }

    void Display()
    {
        var doc=new FlowDocument{FontFamily=FontFamily,FontSize=14,PagePadding=new Thickness(0)};
        if(Navigation.SelectedItem is HelpTopic topic)
        {
            doc.Blocks.Add(new Paragraph(new Run(topic.Title)){FontSize=20,FontWeight=FontWeights.SemiBold,
                Foreground=ColorOf("#196493"),Margin=new Thickness(0,0,0,12)});
            var words=Search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape).ToArray();
            var search=words.Length==0?null:new Regex("("+string.Join("|",words)+")",RegexOptions.IgnoreCase);
            foreach(var line in topic.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                bool bullet=line.StartsWith("- ",StringComparison.Ordinal);
                var p=new Paragraph{Margin=new Thickness(0,0,0,bullet?6:12),LineHeight=21};
                var parts=(bullet?"•  "+line[2..]:line).Split("**");
                for(int i=0;i<parts.Length;i++)
                {
                    var snippets=search?.Split(parts[i])??[parts[i]];
                    for(int j=0;j<snippets.Length;j++)
                    {
                        var run=new Run(snippets[j]);
                        if(i%2!=0)run.FontWeight=FontWeights.SemiBold;
                        if(j%2!=0)run.Background=ColorOf("#FFEF93");
                        p.Inlines.Add(run);
                    }
                }
                doc.Blocks.Add(p);
            }
        }
        else doc.Blocks.Add(new Paragraph(new Run("Совпадений нет. Попробуйте другое слово.")));
        Article.Document=doc;
        Article.ScrollToHome();
    }
}
