using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace NewUI;

internal record City(string Name,string Region,double Latitude,double Longitude,string Zone)
{
    public DateTimeOffset Local(DateTimeOffset utc)
    {
        return TimeZoneInfo.TryFindSystemTimeZoneById(Zone,out var zone)
            ? TimeZoneInfo.ConvertTime(utc,zone) : utc;
    }
}

internal enum Sky { Clear,Partly,Clouds,Fog,Drizzle,Rain,Snow,Sleet,Storm }
internal record Conditions(double Celsius,Sky Sky,bool Night,DateTimeOffset ValidAt,string Source)
{
    public bool Stale(DateTimeOffset now)=>now-ValidAt>=TimeSpan.FromHours(6);
    public string Description=>Sky switch {
        Sky.Clear=>"Ясно",Sky.Partly=>"Переменная облачность",Sky.Clouds=>"Облачно",
        Sky.Fog=>"Туман",Sky.Drizzle=>"Морось",Sky.Rain=>"Дождь",Sky.Sleet=>"Мокрый снег",
        Sky.Snow=>"Снег",_=>"Гроза"};
}

internal static class WeatherApi
{
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(8)};
    static WeatherApi()=>Client.DefaultRequestHeaders.UserAgent.ParseAdd("NewUI-Windows/1.0 (desktop weather widget)");
    static async Task<JsonDocument> Fetch(string url,CancellationToken token)
    {
        var bytes=await Client.GetByteArrayAsync(url,token);
        return JsonDocument.Parse(bytes);
    }

    internal static async Task<City[]> Find(string name,CancellationToken token)
    {
        using var doc=await Fetch($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count=6&language=ru",token);
        if(!doc.RootElement.TryGetProperty("results",out var results)) return [];
        return results.EnumerateArray().Where(x=>x.TryGetProperty("timezone",out _)).Select(x=>
        {
            string Field(string key)=>x.TryGetProperty(key,out var v) ? v.GetString()??"" : "";
            var region=string.Join(", ",new[]{Field("admin1"),Field("country")}.Where(s=>s!="" && s!=Field("name")));
            return new City(Field("name"),region,x.GetProperty("latitude").GetDouble(),x.GetProperty("longitude").GetDouble(),Field("timezone"));
        }).ToArray();
    }

    internal static bool Unavailable(Exception ex)=>ex is HttpRequestException or OperationCanceledException
        or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException;

    internal static async Task<Conditions?> Current(City city,CancellationToken token)
    {
        foreach(var provider in new Func<City,CancellationToken,Task<Conditions>>[]{MetNorway,OpenMeteo})
        {
            if(token.IsCancellationRequested) return null;
            try
            {
                var sample=await provider(city,token);
                var now=DateTimeOffset.UtcNow;
                if(sample.Celsius is >=-100 and <=70 && sample.ValidAt<=now.AddMinutes(5) && !sample.Stale(now))
                    return sample;
            }
            catch(Exception e) when(Unavailable(e)) { }
        }
        return null;
    }

    static async Task<Conditions> MetNorway(City city,CancellationToken token)
    {
        using var doc=await Fetch(FormattableString.Invariant($"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={city.Latitude:F4}&lon={city.Longitude:F4}"),token);
        var now=DateTimeOffset.UtcNow;
        var entry=doc.RootElement.GetProperty("properties").GetProperty("timeseries").EnumerateArray()
            .Last(x=>x.GetProperty("time").GetDateTimeOffset()<=now);
        var data=entry.GetProperty("data");
        var temperature=data.GetProperty("instant").GetProperty("details").GetProperty("air_temperature").GetDouble();
        var code=data.GetProperty("next_1_hours").GetProperty("summary").GetProperty("symbol_code").GetString()??"";
        var sky=code switch {
            _ when code.Contains("thunder")=>Sky.Storm,
            _ when code.Contains("sleet")=>Sky.Sleet,
            _ when code.Contains("snow")=>Sky.Snow,
            _ when code.Contains("lightrain")=>Sky.Drizzle,
            _ when code.Contains("rain")=>Sky.Rain,
            _ when code.StartsWith("clearsky")=>Sky.Clear,
            _ when code.StartsWith("fair") || code.StartsWith("partlycloudy")=>Sky.Partly,
            "cloudy"=>Sky.Clouds,"fog"=>Sky.Fog,_=>throw new JsonException()};
        bool night=code.EndsWith("_night") || (!code.Contains('_') && city.Local(now).Hour is <6 or >=20);
        return new(temperature,sky,night,entry.GetProperty("time").GetDateTimeOffset(),"MET Norway");
    }

    static async Task<Conditions> OpenMeteo(City city,CancellationToken token)
    {
        using var doc=await Fetch(FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={city.Latitude:F4}&longitude={city.Longitude:F4}&current=temperature_2m,weather_code,is_day&timeformat=unixtime"),token);
        var data=doc.RootElement.GetProperty("current");
        var sky=data.GetProperty("weather_code").GetInt32() switch {
            0=>Sky.Clear,1 or 2=>Sky.Partly,3=>Sky.Clouds,45 or 48=>Sky.Fog,
            51 or 53 or 55=>Sky.Drizzle,56 or 57 or 66 or 67=>Sky.Sleet,
            61 or 63 or 65 or 80 or 81 or 82=>Sky.Rain,71 or 73 or 75 or 77 or 85 or 86=>Sky.Snow,
            95 or 96 or 99=>Sky.Storm,_=>throw new JsonException()};
        return new(data.GetProperty("temperature_2m").GetDouble(),sky,data.GetProperty("is_day").GetInt32()==0,
            DateTimeOffset.FromUnixTimeSeconds(data.GetProperty("time").GetInt64()),"Open-Meteo");
    }
}

// One schedule and one cache for all monitors. All state changes run on the WPF dispatcher.
internal sealed class WeatherService
{
    internal record Snapshot(City City,Conditions? Reading);
    internal static readonly WeatherService Shared=new();
    static string DirectoryPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NewUI");
    readonly string file;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMinutes(1)};
    DateTimeOffset next;
    CancellationTokenSource? request;
    internal Snapshot? Current {get;private set;}
    internal bool Offline {get;private set;}
    internal event Action? Changed;

    readonly Func<City,CancellationToken,Task<Conditions?>> fetch;
    internal WeatherService(string? storage=null,Func<City,CancellationToken,Task<Conditions?>>? provider=null)
    {
        fetch=provider??WeatherApi.Current;
        file=storage??Path.Combine(DirectoryPath,"weather.json");
        try
        {
            if(File.Exists(file) && JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file)) is {City:{Name:{Length:>0},Zone:not null}} saved)
                Current=saved;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { }
        timer.Tick+=(_,_)=>Tick();
    }

    internal void Start()
    {
        if(timer.IsEnabled) return;
        timer.Start();
        Tick();
    }

    bool Save(Snapshot value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(value));
            File.Move(file+".tmp",file,true);
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal bool Choose(City city)
    {
        var state=Current?.City==city ? Current : new Snapshot(city,null);
        if(!Save(state)) return false;
        request?.Cancel();
        request=null;
        Current=state;
        Offline=false;
        next=default;
        Tick();
        return true;
    }

    internal void Tick()
    {
        Changed?.Invoke();
        if(Current!=null && request==null && DateTimeOffset.UtcNow>=next) _=Refresh(Current);
    }

    async Task Refresh(Snapshot state)
    {
        using var pending=new CancellationTokenSource();
        request=pending;
        var reading=await fetch(state.City,pending.Token);
        if(pending.IsCancellationRequested) return;
        request=null;
        Offline=reading==null;
        if(reading!=null && (state.Reading==null || reading.ValidAt>=state.Reading.ValidAt || state.Reading.ValidAt>DateTimeOffset.UtcNow))
        {
            Current=state with {Reading=reading};
            Save(Current);
        }
        next=DateTimeOffset.UtcNow.AddMinutes(Offline ? 10 : 30);
        Changed?.Invoke();
    }
}
