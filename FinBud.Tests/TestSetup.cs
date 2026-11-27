using Xunit;

// DatabaseClass is all static state, so tests must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace FinBud.Tests;

public abstract class DatabaseTestBase : IDisposable
{
    protected DatabaseTestBase()
    {
        DatabaseClass.Clear(clearFilters: true, clearOverrides: true, clearCategories: true);
        SafeFile.ClearWarning();
        // Never touch an overrides.json in the working directory: each test gets its own (absent) file.
        OverridesFile = Path.Combine(Path.GetTempPath(), "finbud-test-overrides-" + Guid.NewGuid().ToString("N") + ".json");
        DatabaseClass.OverridesPath = OverridesFile;
        CategoriesFile = Path.Combine(Path.GetTempPath(), "finbud-test-categories-" + Guid.NewGuid().ToString("N") + ".json");
        DatabaseClass.CategoriesPath = CategoriesFile;
        BudgetFile = Path.Combine(Path.GetTempPath(), "finbud-test-budget-" + Guid.NewGuid().ToString("N") + ".json");
        FinBud.Budget.BudgetPath = BudgetFile;
        FinBud.Budget.Reset();
        ReceiptsFile = Path.Combine(Path.GetTempPath(), "finbud-test-receipts-" + Guid.NewGuid().ToString("N") + ".json");
        FinBud.Receipts.ReceiptsPath = ReceiptsFile;
        FinBud.Receipts.Reset();
        ConfigsFile = Path.Combine(Path.GetTempPath(), "finbud-test-configs-" + Guid.NewGuid().ToString("N") + ".json");
        DatabaseClass.ConfigsPath = ConfigsFile;
        // Explicit filters so tests never read a configs.json from the working directory.
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Groceries", PayeeRegexString = "FRESHMART", MemoRegexString = "" });
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Vehicle", PayeeRegexString = "ACME FUEL", MemoRegexString = "" });
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Income", PayeeRegexString = "", MemoRegexString = @"\bWages\b" });
    }

    protected readonly string OverridesFile;
    protected readonly string CategoriesFile;
    protected readonly string BudgetFile;
    protected readonly string ConfigsFile;
    protected readonly string ReceiptsFile;

    public void Dispose()
    {
        // the file itself plus any .bak / .tmp / .corrupt-* left beside it
        foreach (var file in new[] { OverridesFile, CategoriesFile, BudgetFile, ConfigsFile, ReceiptsFile })
        {
            foreach (var path in Directory.GetFiles(Path.GetDirectoryName(file)!, Path.GetFileName(file) + "*"))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }
        GC.SuppressFinalize(this);
    }

    protected static string SamplePath => Path.Combine(AppContext.BaseDirectory, "TestData", "sample-asb.csv");

    protected static RawTransactions Tx(int id, string date, decimal amount, string payee = "SHOP", string memo = "Card")
    {
        var t = new RawTransactions
        {
            UniqueID = id,
            DateTime = DateTime.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            TranType = "DEBIT",
            Payee = payee,
            Memo = memo,
            Amount = amount,
        };
        DatabaseClass.RawTransactions[id] = t;
        return t;
    }

    /// <summary>Every transaction is in exactly one category, and KeyMap agrees with IDArray.</summary>
    protected static void AssertConsistent()
    {
        var all = DatabaseClass.DatabaseItems.Values.SelectMany(i => i.IDArray.Select(id => (id, cat: i.EntityName))).ToList();
        Assert.Equal(DatabaseClass.RawTransactions.Count, all.Count);
        Assert.Equal(all.Count, all.Select(a => a.id).Distinct().Count());
        Assert.Equal(all.Count, DatabaseClass.KeyMap.Count);
        foreach (var (id, cat) in all)
            Assert.Equal(cat, DatabaseClass.KeyMap[id]);
        foreach (var item in DatabaseClass.DatabaseItems.Values)
        {
            Assert.Equal(item.IDArray.Length, item.TotalCount);
            Assert.Equal(item.IDArray.Sum(id => DatabaseClass.RawTransactions[id].Amount), item.TotalAmount);
            Assert.Equal(item.IDArray.Min(id => DatabaseClass.RawTransactions[id].DateTime), item.FirstDateTime);
            Assert.Equal(item.IDArray.Max(id => DatabaseClass.RawTransactions[id].DateTime), item.LastDateTime);
        }
    }
}
