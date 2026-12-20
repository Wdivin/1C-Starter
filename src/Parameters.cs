namespace Starter;

record LaunchKey(string Key,string Description,string Argument="")
{
    public override string ToString()=>Key+"    "+Description;
}

static class Parameters
{
    static string FileName=>Path.Combine(Data,"parameters.json");
    internal static readonly LaunchKey[] BuiltIn=[
        new("/C","Передать параметр в конфигурацию","Строка"),
        new("/UC","Код разрешения входа при блокировке","Код"),
        new("/ClearCache","Очистить кеш при запуске"),
        new("/Debug","Включить отладку"),
        new("/Debug -http","Отладка по HTTP"),
        new("/DebuggerURL","Адрес сервера отладки","URL"),
        new("/DisableStartupMessages","Не показывать стартовые сообщения"),
        new("/DisableStartupDialogs","Не показывать диалоги при запуске"),
        new("/DisableSplash","Скрыть заставку"),
        new("/DisplayAllFunctions","Показать все функции"),
        new("/AllowExecuteScheduledJobs -Off","Отключить регламентные задания в файловой базе"),
        new("/AllowExecuteScheduledJobs -Force","Выполнять регламентные задания в этом сеансе"),
        new("/L","Язык интерфейса","Код языка"),
        new("/VL","Региональные настройки","Код локали"),
        new("/O","Скорость соединения","Normal или Low"),
        new("/URL","Перейти по навигационной ссылке","Ссылка"),
        new("/Out","Файл вывода сообщений","Имя файла"),
        new("/LogUI","Журнал действий пользователя","Имя файла"),
        new("/TESTMANAGER","Менеджер тестирования"),
        new("/TESTCLIENT","Клиент тестирования"),
        new("/TESTCLIENT -TPort","Клиент тестирования на заданном порту","Порт"),
        new("/UseHwLicenses+","Использовать аппаратные ключи защиты"),
        new("/UseHwLicenses-","Не искать аппаратные ключи защиты"),
        new("/SAOnRestart","Запрашивать пароль при повторном запуске")
    ];

    internal static string Append(string text,LaunchKey key,string value)
    {
        string command=key.Key;
        if(key.Argument!="")
        {
            if(string.IsNullOrWhiteSpace(value) || value.Contains('"'))throw new InvalidDataException("Введите значение без двойных кавычек.");
            int trailing=value.Length-value.TrimEnd('\\').Length;
            command+=" \""+value+new string('\\',trailing)+"\"";
        }
        var result=(text.Trim()+" "+command).Trim();
        Launch.Parse(result);
        return result;
    }

    public static void Edit(TextBox target)
    {
        var custom=File.Exists(FileName)?JsonSerializer.Deserialize<List<LaunchKey>>(File.ReadAllText(FileName))??new():new();
        var search=Input();
        var line=Input(target.Text);
        var val=Input();
        var choices=new ListBox{MinHeight=95,Background=Brushes.White};
        LaunchKey? Selected()=>choices.SelectedItem as LaunchKey;

        void Filter(LaunchKey? select=null)
        {
            choices.ItemsSource=custom.Concat(BuiltIn)
                .Where(x=>x.ToString().Contains(search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if(select!=null)choices.SelectedItem=select;
            else if(choices.Items.Count>0)choices.SelectedIndex=0;
            if(Selected()!=null)choices.ScrollIntoView(Selected()!);
        }
        void Modify(LaunchKey? existing)
        {
            var key=Input(existing?.Key??"/");
            var description=Input(existing?.Description??"");
            var takesValue=Check("Запрашивать значение при вставке",existing?.Argument.Length>0);
            LaunchKey? entry=null;
            if(!Dialog("Свой параметр",Stack(Field("Ключ",key),Field("Описание",description),takesValue,
                Label("В справочнике хранится только описание ключа. Значение вводится при вставке.")),()=>{
                string name=key.Text.Trim();
                if(!Regex.IsMatch(name,@"^/[A-Za-z][A-Za-z0-9_+-]*$") || description.Text.Trim()=="")
                    throw new InvalidDataException("Укажите ключ вида /Имя латиницей и описание.");
                Launch.Parse(name);
                if(BuiltIn.Concat(custom).Any(x=>x!=existing && x.Key.Equals(name,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Такой ключ уже есть.");
                entry=new(name,description.Text.Trim(),takesValue.IsChecked==true?"Значение":"");
            }))return;
            if(existing==null)custom.Add(entry!);else custom[custom.IndexOf(existing)]=entry!;
            search.Clear();
            Filter(entry);
        }
        var edit=Btn("Изменить",()=>Modify(Selected()));
        var remove=Btn("Удалить",()=>{
            if(Selected() is {} k && custom.Contains(k) && Ask($"Удалить {k.Key} из справочника?"))
            {custom.Remove(k);Filter();}
        });
        void Insert()
        {
            if(Selected() is not {} key)return;
            if(key.Argument!="" && val.Text.Length==0){val.Focus();return;}
            line.Text=Append(line.Text,key,val.Text);
            line.CaretIndex=line.Text.Length;
            line.ScrollToEnd();
            val.Clear();
        }
        var add=Btn("Вставить",Insert);
        var arg=Field("Значение",val,add,110);
        void Pick()
        {
            val.Clear();
            var key=Selected();
            edit.IsEnabled=remove.IsEnabled=key!=null && custom.Contains(key);
            add.IsEnabled=key!=null;
            val.IsEnabled=!string.IsNullOrEmpty(key?.Argument);
            ((TextBlock)arg.Children[0]).Text=val.IsEnabled?key!.Argument:"Значение";
        }
        choices.SelectionChanged+=(_,_)=>Pick();
        choices.MouseDoubleClick+=(_,e)=>{if(ItemsControl.ContainerFromElement(choices,(DependencyObject)e.OriginalSource)!=null)Run(Insert);};
        search.TextChanged+=(_,_)=>Filter();
        Filter();Pick();
        var top=Field("Поиск",search,width:110);
        var bottom=Stack(arg,Row(Btn("Свой ключ…",()=>Modify(null)),edit,remove),
            Header("Строка параметров"),Field("",line,Btn("Очистить",()=>line.Clear())));
        var body=new DockPanel();
        DockPanel.SetDock(top,Dock.Top);DockPanel.SetDock(bottom,Dock.Bottom);
        body.Children.Add(top);body.Children.Add(bottom);body.Children.Add(choices);
        Dialog("Конструктор параметров запуска",body,()=>{
            Launch.Parse(line.Text);
            ProfileRecovery.Write(FileName,JsonSerializer.Serialize(custom,Json));
            target.Text=line.Text;
        },"Применить",680,535);
    }
}
