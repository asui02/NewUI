using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NewUI;

public partial class MainWindow
{
    readonly WeatherService weather=WeatherService.Shared;
    CancellationTokenSource? cityLookup;

    void InitWeather()
    {
        bool test=Environment.GetCommandLineArgs().Any(a=>a is "--smoke" or "--desktop-test");
        Loaded+=(_,_)=>{
            MenuClock.Text=DateTime.Now.ToString("HH:mm",Russian);
            RenderWeather();
            if(test) return;
            weather.Changed+=RenderWeather;
            weather.Start();
        };
        Closed+=(_,_)=>{
            cityLookup?.Cancel();
            weather.Changed-=RenderWeather;
        };
        Settings.IsVisibleChanged+=(_,_)=>{
            if(!Settings.IsVisible) BackSettings(this,new RoutedEventArgs());
        };
    }

    void RenderWeather()=>DisplayWeather(weather.Current,weather.Offline,DateTimeOffset.UtcNow);

    void DisplayWeather(WeatherService.Snapshot? state,bool offline,DateTimeOffset now)
    {
        var city=state?.City;
        var reading=state?.Reading;
        WeatherSettings.Content=new TextBlock{Text="Погода · "+(city?.Name??"Выбрать город")+"  ›",
            TextTrimming=TextTrimming.CharacterEllipsis};
        WeatherEmpty.Visibility=reading==null ? Visibility.Visible : Visibility.Collapsed;
        WeatherData.Visibility=reading==null ? Visibility.Collapsed : Visibility.Visible;
        WeatherAge.Visibility=Visibility.Collapsed;
        WeatherImage.Set(reading?.Sky??Sky.Rain,reading?.Night??false);
        WeatherCredit.Text=reading?.Source??"";
        WeatherButton.ToolTip=city==null ? "Настроить погоду" : $"{city.Name}, {city.Region} · Изменить город";
        if(city==null || reading==null)
        {
            WeatherPrompt.Text=city?.Name??"Погода";
            WeatherHint.Text=city==null ? "Выбрать город  ›" : offline ? "Нет данных · Повторить  ›" : "Обновление…";
            return;
        }
        var local=city.Local(reading.ValidAt);
        CityName.Text=city.Name;
        Temperature.Text=$"{Math.Round(reading.Celsius,MidpointRounding.AwayFromZero):0}°";
        WeatherLocal.Text=local.ToString("HH:mm · d MMM",Russian);
        WeatherKind.Text=reading.Description;
        WeatherIcon.Set(reading.Sky,reading.Night);
        WeatherButton.ToolTip=$"{city.Name} · {reading.Celsius:0.#} °C, {reading.Description}\n{reading.Source} · {local:dd.MM.yyyy HH:mm} (UTC{local:zzz})";
        if(reading.Stale(now))
        {
            WeatherAge.Text=$"Актуально на {local:dd.MM.yyyy} в {local:HH:mm} (местн.)";
            WeatherAge.Visibility=Visibility.Visible;
        }
    }

    void OpenWeather(object sender,RoutedEventArgs e)
    {
        if(activePanel!=Settings) Toggle(Settings);
        SettingsHome.Visibility=Visibility.Collapsed;
        CitySettings.Visibility=Visibility.Visible;
        CityInput.Text=weather.Current?.City.Name??"";
        CityInput.SelectAll();
        CityInput.Focus();
        CityMatches.Children.Clear();
        CityStatus.Text="Введите город и нажмите Enter.";
        if(weather.Offline && weather.Current!=null) weather.Choose(weather.Current.City);
    }

    void BackSettings(object sender,RoutedEventArgs e)
    {
        cityLookup?.Cancel();
        CitySettings.Visibility=Visibility.Collapsed;
        UpdatePage.Visibility=Visibility.Collapsed;
        SettingsHome.Visibility=Visibility.Visible;
    }

    void CityKey(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter) return;
        e.Handled=true;
        LookupCity(sender,e);
    }

    async void LookupCity(object sender,RoutedEventArgs e)
    {
        cityLookup?.Cancel();
        CityMatches.Children.Clear();
        string term=CityInput.Text.Trim();
        if(term.Length<2) { CityStatus.Text="Введите хотя бы две буквы."; return; }
        CityStatus.Text="Поиск…";
        using var search=new CancellationTokenSource();
        cityLookup=search;
        try
        {
            var matches=await WeatherApi.Find(term,search.Token);
            if(search.IsCancellationRequested) return;
            CityStatus.Text=matches.Length==0 ? "Город не найден. Уточните название." : "Выберите город";
            foreach(var match in matches)
            {
                var button=new Button{Content=new TextBlock{Text=match.Name+" · "+match.Region,TextWrapping=TextWrapping.Wrap},
                    HorizontalContentAlignment=HorizontalAlignment.Stretch};
                button.Click+=(_,_)=>{
                    if(!weather.Choose(match)) { CityStatus.Text="Не удалось сохранить город."; return; }
                    BackSettings(this,e);
                    Toggle(Drawer);
                };
                CityMatches.Children.Add(button);
            }
        }
        catch(Exception ex) when(WeatherApi.Unavailable(ex))
        {
            if(!search.IsCancellationRequested) CityStatus.Text="Сервис поиска недоступен. Повторите позже.";
        }
        finally { if(cityLookup==search) cityLookup=null; }
    }
}
