namespace Starter;

// The artwork is shared, but each menu and toolbar gets its own WPF Image.
static class MenuArt
{
    static readonly Dictionary<string,DrawingImage> cache=new();

    internal static Image? Icon(string command)=>Source(command) is {} source ?
        new Image{Source=source,Width=16,Height=16,VerticalAlignment=VerticalAlignment.Center}:null;

    internal static DrawingImage? Source(string command)
    {
        if(cache.TryGetValue(command,out var source))return source;
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,16,16));
            if(!Draw(dc,command))return null;
        }
        var image=new DrawingImage(drawing);
        image.Freeze();
        return cache[command]=image;
    }

    static bool Draw(DrawingContext dc,string command)
    {
        const string blue="#316D9F",sky="#4788BF",ice="#DFEFFA",green="#249263",
            slate="#51697D",red="#B44841",gold="#CE8315",white="#FFFFFF",teal="#25837E";
        void Fill(string color,string path)=>dc.DrawGeometry(ColorOf(color),null,Geometry.Parse(path));
        void Stroke(string color,string path,double width=1.4)
        {
            var pen=new Pen(ColorOf(color),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            dc.DrawGeometry(null,pen,Geometry.Parse(path));
        }
        void Box(string color,double x,double y,double w,double h,double radius=1)=>
            dc.DrawRoundedRectangle(ColorOf(color),null,new Rect(x,y,w,h),radius,radius);
        void Dot(string color,double x,double y,double radius)=>dc.DrawEllipse(ColorOf(color),null,new Point(x,y),radius,radius);
        void Plus()
        {
            Dot(white,11.5,11.5,4.7);
            Dot(green,11.5,11.5,4.1);
            Stroke(white,"M9.5,11.5 H13.5 M11.5,9.5 V13.5",1.5);
        }
        void ListCard()
        {
            Box(blue,1,1,11,14,1.6);
            Box(white,2,2,9,12);
            Fill(sky,"M3,4 H4.5 V5.5 H3 Z M3,7 H4.5 V8.5 H3 Z M3,10 H4.5 V11.5 H3 Z");
            Stroke(slate,"M6,4.75 H9.5 M6,7.75 H9.5 M6,10.75 H9.5",1.1);
        }
        void Folder()
        {
            Fill(gold,"M1,3 Q1,2 2,2 H6 L8,4 H14 Q15,4 15,5 V13 H1 Z");
            Box("#FFDD87",2,5,12,7);
            Fill("#ECAA39","M1,13 L2.7,6.5 H16 L14,13.5 H2 Q1,13.5 1,13");
        }
        void Screen()
        {
            Box(blue,1,2,14,10,1.4);
            Box(ice,2.4,3.4,11.2,7.1,0.4);
            Fill(slate,"M7,12 H9 V13.5 H12 V15 H4 V13.5 H7 Z");
        }
        void Magnifier()
        {
            Dot(white,9.4,9.2,4.5);
            Dot(blue,9.4,9.2,3.8);
            Dot("#E5F5FB",9.4,9.2,2.4);
            Stroke(blue,"M12,12 L14.9,14.9",2);
        }
        void Arrow(bool up,string color)
        {
            Stroke(color,up?"M8,14 V2 M3,7 L8,2 13,7":"M8,2 V14 M3,9 L8,14 13,9",1.7);
        }
        switch(command)
        {
            case "Ошибка":
                Dot("#C34C3B",8,8,7.4);
                Stroke(white,"M5.4,5.4 L10.6,10.6 M10.6,5.4 L5.4,10.6",1.65);
                break;
            case "Предупреждение":
                Fill("#C87A18","M6.9,1.8 Q8,-0.1 9.1,1.8 L15.4,13 Q16.2,14.8 14.1,14.8 H1.9 Q-0.2,14.8 0.6,13 Z");
                Stroke(white,"M8,5.6 V9.6",1.7);
                Dot(white,8,12.2,0.9);
                break;
            case "Руководство пользователя":
                Dot(blue,8,8,7.3);
                Stroke(white,"M5.55,5.7 C5.7,2.6 10.7,2.7 10.45,5.7 C10.3,7.55 8,7.3 8,9.45",1.75);
                Dot(white,8,12,1);
                break;
            case "Проверить обновления…":
                Stroke(blue,"M2,7 A6,6 0 0 1 12.9,4.4 M14,9 A6,6 0 0 1 3.1,11.6",1.6);
                Fill(blue,"M14.2,1 L14.2,6 9.4,5.5 Z M1.8,15 V10 L6.6,10.5 Z");
                Stroke(green,"M5.2,8 L7.25,10 10.9,6.2",1.8);
                break;
            case "Сохранить копию списка…" or "Восстановить список…":
                Fill(blue,"M1,5 Q1,4 2,4 H4 L5.6,2 H10.4 L12,4 H14 Q15,4 15,5 V12 Q15,13 14,13 H2 Q1,13 1,12 Z");
                Box("#80B6DC",1,5,14,1.5,0);
                Dot(white,7.7,8.6,3.6);
                Dot(blue,7.7,8.6,2.5);
                Dot(ice,7,7.9,0.9);
                if(command=="Сохранить копию списка…")Plus();
                else
                {
                    Box(white,8,7,8,9,1.3);
                    Box(slate,8.6,7.6,7,8);
                    Box(white,9.6,8.6,5,6,0.3);
                    Stroke(blue,"M10.6,10 H13.5 M10.6,12 H13.5 M10.6,13.5 H13.5",0.95);
                }
                break;
            case "Открыть папку сохранений" or "Открыть каталог":
                Folder();
                if(command=="Открыть папку сохранений")
                {
                    Box(white,7,6,9,10);
                    Box(blue,8,7,7,8);
                    Stroke(white,"M10,9 H13 M10,11 H13 M10,13 H12",1);
                }
                break;
            case "Настроить колонки…":
                Box(blue,1,2,14,12);
                Box(ice,2,5,12,8,0);
                Fill(blue,"M6,4 H7 V13 H6 Z M10,4 H11 V13 H10 Z");
                break;
            case "Найти базы на диске…":
                Box(slate,1,2,12,10);
                Box(ice,2,3,10,5);
                Dot("#86DBA6",3.5,10,0.85);
                Magnifier();
                break;
            case "Обмен с 1С":
                Stroke(green,"M1.5,5 H14 L10.5,1.6 M14,5 L10.5,8",1.65);
                Stroke(blue,"M14.5,11 H2 L5.5,14.4 M2,11 L5.5,8",1.65);
                break;
            case "Получить из штатного списка…" or "Передать в штатный список…":
                ListCard();
                Dot(white,11.5,10.5,5);
                if(command=="Получить из штатного списка…")
                    Stroke(green,"M11.5,6.5 V14 M8.3,11 L11.5,14.2 14.7,11",1.8);
                else Stroke(blue,"M11.5,14 V6.5 M8.3,9.7 L11.5,6.5 14.7,9.7",1.8);
                break;
            case "Из файла .v8i или .v8sx…" or "Импорт из StartManager…":
                Fill(blue,"M2,1 H10 L14,5 V15 H2 Z");
                Fill(ice,"M3,2 H9 V6 H13 V14 H3 Z");
                Stroke(green,"M1,10 H10 M7,7 L10,10 7,13",1.8);
                break;
            case "Общие списки…":
                Stroke(slate,"M8,6 V8 H3.5 V11 M8,8 H12.5 V11");
                Box(blue,4,1,8,5);
                Box(teal,0.5,10,6,5);
                Box(teal,9.5,10,6,5);
                break;
            case "Расписание копий…":
                Box(blue,1,2,13,12,1.6);
                Box(ice,2,5,11,8,0);
                Stroke(slate,"M4,1 V3 M11,1 V3",1.8);
                Fill(blue,"M3,6 H5 V8 H3 Z M6,6 H8 V8 H6 Z M3,9 H5 V11 H3 Z");
                Dot(white,11,11,5);Dot(teal,11,11,4.5);Dot(white,11,11,3.2);
                Stroke(teal,"M11,9 V11 L12.6,12.1",1.25);
                break;
            case "Свернуть в трей":
                Stroke(slate,"M1.5,10 V13.5 H14.5 V10",1.6);
                Stroke(blue,"M8,1.5 V10 M4.5,6.5 L8,10 11.5,6.5",1.8);
                break;
            case "Веб-публикация" or WebPublication.Browser:
                Dot(ice,8,8,7);
                dc.DrawEllipse(null,new Pen(ColorOf(blue),1.35),new Point(8,8),6.8,6.8);
                dc.DrawEllipse(null,new Pen(ColorOf(teal),1.15),new Point(8,8),3.05,6.7);
                Stroke(blue,"M1.9,5.5 H14.1 M1.9,10.5 H14.1",1.1);
                break;
            case "Файловая база":
                Fill("#306DAB","M1,2 H6 L8,4 H14 Q15,4 15,5 V13 H1 Z");
                Fill("#E4F2FD","M2,5 H14 V11 H2 Z");
                Fill("#529BCE","M0,6 H16 L14.5,14 H1.5 Z");
                Fill(white,"M3,8 H10 V9.5 H3 Z");
                break;
            case "Серверная база":
                Fill("#33766D","M7,6 H9 V10 H14 V12 H12 V11 H4 V12 H2 V10 H7 Z M1,12 H5 V15 H1 Z M6,12 H10 V15 H6 Z M11,12 H15 V15 H11 Z");
                Fill("#19877D","M3,2.5 C3,0 13,0 13,2.5 V6 C13,8.8 3,8.8 3,6 Z");
                Fill("#D9FFF0","M3,2.4 C3,4.9 13,4.9 13,2.4 V3.6 C13,6.1 3,6.1 3,3.6 Z");
                break;
            case "Группа":
                Folder();
                break;
            case "Установленные платформы…" or "Программный…":
                Screen();
                if(command=="Установленные платформы…")
                    Fill(blue,"M4,5 H12 V6.5 H4 Z M4,7.5 H10 V9 H4 Z");
                break;
            case "Сменить мастер-пароль…":
                Dot(gold,5,5,4.4);Dot(white,5,5,2.1);
                Stroke(gold,"M8,8 L14,14 M11,11 L13,9 M13,13 L15,11",1.9);
                break;
            case "Заблокировать пароли":
                Stroke(slate,"M4.5,7 V5 A3.5,3.5 0 1 1 11.5,5 V7",1.7);
                Box(gold,2,6,12,9,1.5);
                Dot(white,8,9.5,1.25);
                Stroke(white,"M8,10 V12",1.4);
                break;
            case "Настройки…":
                Fill(slate,"M6.5,1 H9.5 L10,3 11,3.5 12.9,2.6 14.5,5.2 13,6.6 13,8.9 15,10 13.4,13 11,12.3 10,13 9.5,15 H6.5 L6,13 4.7,12.3 2.7,13 1,10.2 2.8,8.8 2.8,6.5 1,5.4 2.7,2.6 4.8,3.5 6,3 Z");
                Dot(white,8,8,3.3);Dot(blue,8,8,1.8);
                break;
            case "С параметрами…" or "Назначить версию…":
                Stroke(slate,"M2,3.5 H14 M2,8 H14 M2,12.5 H14");
                Dot(blue,5,3.5,2);Dot(blue,11,8,2);Dot(blue,7,12.5,2);
                break;
            case "1С:Предприятие" or WebPublication.Thin:
                Fill(green,"M3.5,1.5 L14,8 3.5,14.5 Z");
                break;
            case "Конфигуратор":
                Fill("#BA621D","M14,4 A4.1,4.1 0 0 1 9.1,9 L4,14.4 A2,2 0 0 1 1.6,11.8 L7,6.6 A4.1,4.1 0 0 1 12,1.5 L9.5,4 11.6,6.2 Z");
                Dot(white,3.3,12.6,0.8);
                break;
            case "Выбрать пользователя…" or "Другой пользователь…" or "Пользовательский…":
                Dot(blue,7.5,4.5,3.3);
                Fill(blue,"M1.6,14 C1.6,7 13.4,7 13.4,14 Z");
                break;
            case "Разовый запуск":
                Fill(gold,"M8,1 H13 L9,6 H14 L5,15 7,9 H2 Z");
                break;
            case "Добавить базу…":
                Fill(teal,"M1,4 C1,0 14,0 14,4 V12 C14,16 1,16 1,12 Z");
                Stroke(white,"M1,4 C1,8 14,8 14,4 M1,8 C1,12 14,12 14,8",1.1);
                Plus();
                break;
            case "Создать группу…":
                Folder();Plus();
                break;
            case "Избранное" or "В избранное / из избранного" or "Добавить в избранное" or "Убрать из избранного":
                Fill(gold,"M8,0.8 L10,5.6 15.4,6 11.3,9.5 12.5,15 8,12 3.5,15 4.7,9.5 0.6,6 6,5.6 Z");
                if(command=="Убрать из избранного"){Dot(red,12,12,4);Stroke(white,"M10,12 H14");}
                break;
            case "Порядок на этом уровне" or "Сортировать внутри группы":
                Stroke(slate,"M5,3.5 H14 M5,8 H11 M5,12.5 H8",1.7);
                Dot(blue,2,3.5,1);Dot(blue,2,8,1);Dot(blue,2,12.5,1);
                break;
            case "Переместить в группу…" or "Переместить группу…":
                Folder();Dot(white,10.5,10.7,4.9);
                Stroke(blue,"M6.8,10.5 H14 M11,7.5 L14,10.5 11,13.5",1.65);
                break;
            case "Убрать из списка…" or "Удалить группу…":
                Fill(red,"M3,5 H13 L12,14.5 H4 Z M2,2.5 H6 V1 H10 V2.5 H14 V4 H2 Z");
                Stroke(white,"M6.5,7 V12.4 M9.5,7 V12.4",1.2);
                break;
            case "Очистить кеш…" or "Очистить кеш" or "Оба…":
                Stroke(slate,"M7,9 L14,2",2.3);
                Fill(gold,"M1,12 L6,6 10,10 7,15 H2 Z");
                Stroke(slate,"M5,7 L9,11",1.7);
                break;
            case "Выборочная очистка…" or "Проверить целостность…":
                ListCard();Dot(white,11,11,5);
                Stroke(green,"M7.5,11 L10.2,13.5 15,7.7",2);
                break;
            case "Резервное копирование…":
                Box(slate,1,9,14,5);Dot(white,12,11.5,1);
                Stroke(blue,"M8,1 V7.5 M4.8,4.5 L8,7.5 11.2,4.5",1.7);
                break;
            case "Недавние" or "История и восстановление…":
                Stroke(teal,"M2.2,6 A6.1,6.1 0 1 1 2.1,10 M8,4.5 V8 L11,10",1.55);
                Fill(teal,"M0.5,2 L0.7,7 5.5,6 Z");
                break;
            case "Создать копию базы…":
                Box(slate,1,1,10,11);Box(ice,2.3,2.3,7.4,8.4,0);
                Box(blue,5,5,10,10);Box(white,6.4,6.4,7.2,7.2,0);
                break;
            case "Диагностический отчёт…":
                Fill(blue,"M2,1 H11 L14,4 V15 H2 Z");
                Fill(white,"M3,2 H10 V5 H13 V14 H3 Z");
                Stroke(slate,"M5,4 H8 M5,6 H11",1);
                Stroke(teal,"M5,12 V10 M8,12 V8 M11,12 V9",1.7);
                break;
            case "Карточка базы…" or "О программе":
                Dot(blue,8,8,7);
                Dot(white,8,4.6,1.1);Stroke(white,"M8,7.5 V11.5",1.8);
                break;
            case "Свойства информационной базы…":
                Fill(blue,"M1.2,14.8 L2,10.5 10.8,1.7 Q12,0.5 14.4,3 Q15.5,4 14.3,5.2 L5.5,14 Z");
                Stroke(white,"M9.7,3 L13,6.3 M2,10.7 L5.3,14",1.2);
                break;
            case "Выше" or "Ниже":
                Arrow(command=="Выше",blue);
                break;
            case "По имени А → Я":
                Stroke(blue,"M2,3 H6 M2,8 H10 M2,13 H14",2);
                break;
            case "По имени Я → А":
                Stroke(blue,"M2,3 H14 M2,8 H10 M2,13 H6",2);
                break;
            case "Свернуть" or "Развернуть":
                Box(slate,1,1,14,14,2);Box(white,2.4,2.4,11.2,11.2,1);
                Stroke(blue,command=="Свернуть"?"M5,8 H11":"M5,8 H11 M8,5 V11",1.6);
                break;
            case "Снять выделение" or "Выход":
                Stroke(command=="Выход"?red:slate,"M3.5,3.5 L12.5,12.5 M3.5,12.5 L12.5,3.5",1.8);
                break;
            default:return false;
        }
        return true;
    }
}
