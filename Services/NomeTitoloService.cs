using Newtonsoft.Json;

namespace BotCripto.Services;

// Nome del titolo (colonna NomeTitolo) preso dall'elenco coins/markets di CoinGecko, che CryptoDataService
// scarica già per i volumi: nessuna richiesta in più. I nomi vengono salvati in una cache su disco condivisa
// dai bot cripto (%LOCALAPPDATA%\BotIsin\nomi_crypto_cache.json), separata da quella dei bot sulle azioni
// perché lo stesso simbolo può indicare titoli diversi. Le crypto fuori dall'elenco restano senza nome.
public static class NomeTitoloService
{
    public const int MaxLength = 200;

    private static readonly object Sync = new();
    private static readonly string CacheFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BotIsin", "nomi_crypto_cache.json");

    private static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase); // simbolo -> nome
    private static bool _loaded;

    // Nome in cache (null se non disponibile). Usato da BotDbContext prima di ogni salvataggio.
    public static string? GetCached(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return null;
        lock (Sync)
        {
            EnsureLoaded();
            return Cache.TryGetValue(symbol, out var name) ? name : null;
        }
    }

    // Aggiorna la cache con le coppie simbolo -> nome appena scaricate.
    public static void Update(IReadOnlyDictionary<string, string?> names)
    {
        lock (Sync)
        {
            EnsureLoaded();
            int changed = 0;
            foreach (var (symbol, value) in names)
            {
                var name = value?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (name.Length > MaxLength) name = name[..MaxLength];
                if (Cache.TryGetValue(symbol, out var current) && current == name) continue;
                Cache[symbol] = name;
                changed++;
            }

            if (changed == 0) return;
            SaveToDisk();
            Console.WriteLine($"🏷️  Nomi dei titoli: {changed} simboli aggiornati in cache");
        }
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        WithFileLock(() =>
        {
            foreach (var (symbol, name) in ReadFile())
                Cache.TryAdd(symbol, name);
        });
    }

    // Unisce la cache a quella su disco (un altro bot cripto può averla aggiornata) e la riscrive.
    private static void SaveToDisk() => WithFileLock(() =>
    {
        var merged = new SortedDictionary<string, string>(ReadFile(), StringComparer.OrdinalIgnoreCase);
        foreach (var (symbol, name) in Cache)
            merged[symbol] = name;

        Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
        var tmp = CacheFile + ".tmp";
        File.WriteAllText(tmp, JsonConvert.SerializeObject(merged, Formatting.Indented));
        File.Move(tmp, CacheFile, overwrite: true);
    });

    private static Dictionary<string, string> ReadFile() =>
        File.Exists(CacheFile)
            ? JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(CacheFile)) ?? new()
            : new();

    private static void WithFileLock(Action action)
    {
        try
        {
            using var mutex = new Mutex(false, "BotNomiCryptoCache");
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) return;
            }
            catch (AbandonedMutexException) { }
            try { action(); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️  Cache nomi {CacheFile}: {ex.Message}");
        }
    }
}
