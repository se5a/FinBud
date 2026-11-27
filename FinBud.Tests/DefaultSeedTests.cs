using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>The shipped default categories and filters. Temp folders and made-up transaction text only.</summary>
public class DefaultSeedTests : DatabaseTestBase, IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "finbud-test-seed-" + Guid.NewGuid().ToString("N"));
    private readonly string _root, _cwd;
    private readonly StringWriter _log = new();

    public DefaultSeedTests()
    {
        _root = Path.Combine(_temp, "data", "FinBud");
        _cwd = Path.Combine(_temp, "cwd");
        Directory.CreateDirectory(_cwd);
    }

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
        base.Dispose();
    }

    private static readonly string[] ExpectedCategories =
    {
        "Transport", "Vehicle", "Gas", "WOF/Service/Rego", "Living Expenses", "Clothing", "Groceries", "Housing", "Energy",
        "Internet", "Power", "Cooking Gas", "Mortgage", "Rates", "Insurance", "Income", "Investments", "IT", "Phone", "AI",
        "Luxuries", "Drink", "EatOut",
    };

    [Fact]
    public void Categories_AreTheAgreedTree()
    {
        var (names, parents) = DefaultSeed.Categories();
        Assert.Equal(ExpectedCategories, names);
        var expected = new Dictionary<string, string>
        {
            ["Vehicle"] = "Transport", ["Gas"] = "Vehicle", ["WOF/Service/Rego"] = "Vehicle",
            ["Clothing"] = "Living Expenses", ["Groceries"] = "Living Expenses",
            ["Energy"] = "Housing", ["Internet"] = "Energy", ["Power"] = "Energy", ["Cooking Gas"] = "Energy",
            ["Mortgage"] = "Housing", ["Rates"] = "Housing", ["Insurance"] = "Housing",
            ["Phone"] = "IT", ["AI"] = "IT", ["Drink"] = "Luxuries", ["EatOut"] = "Luxuries",
        };
        Assert.Equal(expected.OrderBy(p => p.Key), parents.OrderBy(p => p.Key));
        Assert.DoesNotContain(DatabaseClass.OtherIncome, names);
        Assert.DoesNotContain(DatabaseClass.OtherDebit, names);
    }

    [Fact]
    public void EveryFilter_IsValid_CaseInsensitive_OnOneField_AndNamesASeededCategory()
    {
        var names = DefaultSeed.Categories().Categories;
        var filters = DefaultSeed.Filters();
        Assert.Equal(26, filters.Count);   // 13 categories, payee-only then memo-only
        foreach (var f in filters)
        {
            Assert.Contains(f.EntityName, names);
            Assert.True(f.IgnoreCase, f.EntityName);
            Assert.True(f.PayeeRegexString == "" ^ f.MemoRegexString == "", f.EntityName);
            Assert.Equal("", DatabaseClass.ValidateFilter(f));
        }
        Assert.All(filters.Take(13), f => Assert.Equal("", f.MemoRegexString));
        Assert.Equal(filters.Take(13).Select(f => (f.EntityName, f.PayeeRegexString)), filters.Skip(13).Select(f => (f.EntityName, f.MemoRegexString)));
    }

    [Fact]
    public void Seed_HasNoGenericTerms()
    {
        string all = DefaultSeed.FiltersJson.ToLowerInvariant();
        foreach (var generic in new[] { "eftpos", "debit", "cafe", "wage" })
            Assert.DoesNotContain(generic, all);
    }

    private static string Categorise(string payee, string memo)
    {
        DatabaseClass.FilterConfigList.Clear();
        DatabaseClass.FilterConfigList.AddRange(DefaultSeed.Filters());
        return DatabaseClass.FilterCategoryFor(new RawTransactions { UniqueID = 1, Payee = payee, Memo = memo, Amount = -10m, TranType = "DEBIT" });
    }

    [Theory]
    [InlineData("Countdown", "Groceries"), InlineData("WOOLWORTHS SAMPLETOWN", "Groceries"), InlineData("NEW WORLD SAMPLE", "Groceries")]
    [InlineData("PAK N SAVE SAMPLE", "Groceries"), InlineData("Pak'nSave", "Groceries"), InlineData("PAKNSAVE", "Groceries")]
    [InlineData("FRESHCHOICE SAMPLE", "Groceries"), InlineData("FOUR SQUARE SAMPLE", "Groceries")]
    [InlineData("VINZ SAMPLE", "Vehicle"), InlineData("VTNZ", "Vehicle"), InlineData("BRIDGESTONE", "Vehicle"), InlineData("REPCO", "Vehicle")]
    [InlineData("SUPERCHEAP AUTO", "Vehicle"), InlineData("NZ TRANSPORT AGENCY", "Vehicle")]
    [InlineData("BP CONNECT SAMPLE", "Gas"), InlineData("Z ENERGY SAMPLE", "Gas"), InlineData("MOBIL SAMPLE", "Gas")]
    [InlineData("CALTEX", "Gas"), InlineData("GULL SAMPLE", "Gas"), InlineData("WAITOMO FUEL SAMPLE", "Gas"), InlineData("WAITOMO PETROLEUM", "Gas")]
    [InlineData("DOMINOS SAMPLE", "EatOut"), InlineData("Domino's", "EatOut"), InlineData("MCDONALD'S SAMPLE", "EatOut"), InlineData("Mcdonalds", "EatOut")]
    [InlineData("KFC", "EatOut"), InlineData("BURGER KING", "EatOut"), InlineData("SUBWAY", "EatOut"), InlineData("PIZZA HUT", "EatOut")]
    [InlineData("HELL PIZZA", "EatOut"), InlineData("BURGERFUEL", "EatOut"), InlineData("STARBUCKS", "EatOut")]
    [InlineData("LIQUORLAND", "Drink"), InlineData("SUPER LIQUOR", "Drink"), InlineData("THIRSTY LIQUOR", "Drink")]
    [InlineData("SHARESIES", "Investments"), InlineData("HATCH INVEST", "Investments"), InlineData("INVESTNOW", "Investments"), InlineData("KERNEL WEALTH", "Investments")]
    [InlineData("VODAFONE", "Phone"), InlineData("ONE NZ", "Phone"), InlineData("SPARK NZ", "Phone"), InlineData("SPARK NEW ZEALAND", "Phone"), InlineData("2DEGREES", "Phone"), InlineData("SKINNY MOBILE", "Phone")]
    [InlineData("MERCURY NZ", "Power"), InlineData("MERCURY ENERGY", "Power"), InlineData("MERIDIAN ENERGY", "Power"), InlineData("GENESIS ENERGY", "Power"), InlineData("CONTACT ENERGY", "Power")]
    [InlineData("POWERSHOP", "Power"), InlineData("ELECTRIC KIWI", "Power")]
    [InlineData("LANTERN INSURANCE", "Insurance"), InlineData("AA INSURANCE", "Insurance"), InlineData("AMI INSURANCE", "Insurance")]
    [InlineData("STATE INSURANCE", "Insurance"), InlineData("TOWER INSURANCE", "Insurance"), InlineData("SOUTHERN CROSS HEALTH SOCIETY", "Insurance"), InlineData("SOUTHERN CROSS INSURANCE", "Insurance")]
    [InlineData("MITRE 10 SAMPLE", "Housing"), InlineData("BUNNINGS", "Housing")]
    [InlineData("THE WAREHOUSE", "Living Expenses"), InlineData("KMART", "Living Expenses"), InlineData("FARMERS TRADING", "Living Expenses"), InlineData("FARMERS DEPARTMENT STORE", "Living Expenses")]
    [InlineData("CHEMIST WAREHOUSE", "Living Expenses")]
    [InlineData("NETFLIX.COM", "Luxuries"), InlineData("SPOTIFY", "Luxuries"), InlineData("DISNEY PLUS", "Luxuries"), InlineData("Disney+", "Luxuries")]
    [InlineData("NEON TV", "Luxuries"), InlineData("YOUTUBE PREMIUM", "Luxuries")]
    [InlineData("UBER TRIP", "Transport"), InlineData("AIR NZ", "Transport"), InlineData("AIR NEW ZEALAND", "Transport")]
    [InlineData("JETSTAR", "Transport"), InlineData("AT HOP", "Transport"), InlineData("SNAPPER TOP UP", "Transport"), InlineData("SNAPPER CARD", "Transport")]
    public void EveryChain_MatchesOnThePayee_OrTheMemo(string merchant, string category)
    {
        Assert.Equal(category, Categorise(merchant, "Card 1234"));
        Assert.Equal(category, Categorise("SAMPLE PAYEE", "4835-****-1234 Df " + merchant));
    }

    [Theory]
    [InlineData("UBER EATS")]               // not a ride
    [InlineData("MOBILE PHONE CASES")]      // not Mobil
    [InlineData("SPARKLING WATER CO")]      // not Spark
    [InlineData("WAREHOUSE STATIONERY")]    // not The Warehouse
    [InlineData("DISNEY STORE")]            // not Disney+
    [InlineData("SAMPLE CAFE")]
    [InlineData("EFTPOS PURCHASE")]
    [InlineData("TOWERING TREES LTD")]
    [InlineData("AMIGO TACOS")]
    // review probes: chain names that are also common words
    [InlineData("SKY TOWER")]
    [InlineData("TOWER JUNCTION FOOD COURT")]
    [InlineData("SOUTHERN CROSS FERRY")]
    [InlineData("FARMERS MARKET SAMPLETOWN")]
    [InlineData("WAITOMO CAVES")]
    [InlineData("RED SNAPPER CAFE")]
    [InlineData("HATCH CAFE SAMPLE")]
    [InlineData("KERNEL COFFEE")]
    [InlineData("GENESIS CHURCH")]
    [InlineData("MERCURY BAY CAFE")]
    [InlineData("NEON NIGHTS BAR")]
    [InlineData("SKINNY COFFEE CO")]
    [InlineData("AMI STADIUM")]
    [InlineData("MERIDIAN MALL")]
    [InlineData("SPARK ARENA")]
    [InlineData("BRIGHT SPARK ELECTRICAL")]
    [InlineData("SEAGULL SAMPLE")]
    public void WordMatching_DoesNotMisfire_OnSimilarText(string text)
    {
        Assert.Equal(DatabaseClass.OtherDebit, Categorise(text, text));
    }

    [Fact]
    public void CreateDefultConfig_WithoutConfigs_UsesTheSeed_OtherwiseTheFile()
    {
        DatabaseClass.FilterConfigList.Clear();
        DatabaseClass.CreateDefultConfig();
        Assert.Equal(DefaultSeed.Filters(), DatabaseClass.FilterConfigList);

        File.WriteAllText(ConfigsFile, "[{\"EntityName\":\"Sample\",\"PayeeRegexString\":\"SAMPLEMART\",\"MemoRegexString\":\"\",\"IgnoreCase\":true}]");
        DatabaseClass.FilterConfigList.Clear();
        DatabaseClass.CreateDefultConfig();
        Assert.Equal(new[] { "Sample" }, DatabaseClass.FilterConfigList.Select(f => f.EntityName));
    }

    [Fact]
    public void FreshDataFolder_GetsTheSeed_ThroughTheNormalLoaders()
    {
        DataFolder.Initialise(_root, new[] { _cwd }, _log);

        Assert.Equal(new[] { DataFolder.DoneMarker, "categories.json", "configs.json" }, Directory.GetFiles(_root).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Contains("default categories", _log.ToString());
        DatabaseClass.FilterConfigList.Clear();
        DatabaseClass.CreateDefultConfig();
        Assert.Equal(DefaultSeed.Filters(), DatabaseClass.FilterConfigList);
        DatabaseClass.LoadCategories();
        Assert.Equal(ExpectedCategories, DatabaseClass.DefinedCategories);
        Assert.Equal("Vehicle", DatabaseClass.CategoryParents["Gas"]);
        Assert.Equal("Energy", DatabaseClass.CategoryParents["Cooking Gas"]);
        Assert.Empty(DatabaseClass.ManualOverrides);
        Assert.False(File.Exists(Path.Combine(_root, "budget.json")));
        Assert.Equal("", SafeFile.Warning);
    }

    [Theory]
    [InlineData("configs.json")]
    [InlineData("categories.json")]
    [InlineData("budget.json")]
    [InlineData("receipts.json")]
    public void ExistingSettingsFile_IsNeverOverwritten_AndNoSeedIsAdded(string existing)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, existing), "user data");

        DataFolder.Initialise(_root, new[] { _cwd }, _log);

        Assert.Equal(new[] { existing }, Directory.GetFiles(_root).Select(Path.GetFileName).Where(n => n != DataFolder.DoneMarker));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(_root, existing)));
    }

    [Fact]
    public void MigratedFiles_AreNeverOverwritten_AndNoSeedIsAdded()
    {
        File.WriteAllText(Path.Combine(_cwd, "configs.json"), "[]");
        File.WriteAllText(Path.Combine(_cwd, "overrides.json"), "{\"7\":\"Sample\"}");

        DataFolder.Initialise(_root, new[] { _cwd }, _log);

        Assert.Equal("[]", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.False(File.Exists(Path.Combine(_root, "categories.json")));
        Assert.DoesNotContain("default categories", _log.ToString());
    }

    [Fact]
    public void WriteIfFresh_SecondCall_ChangesNothing()
    {
        Directory.CreateDirectory(_root);
        Assert.True(DefaultSeed.WriteIfFresh(_root, _log));
        File.WriteAllText(Path.Combine(_root, "configs.json"), "[]");   // the user edits their filters
        Assert.False(DefaultSeed.WriteIfFresh(_root, _log));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(_root, "configs.json")));
    }
}
