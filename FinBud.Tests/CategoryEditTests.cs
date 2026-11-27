using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>Renaming and deleting categories, keeping every file in step. Synthetic data only.</summary>
public class CategoryEditTests : DatabaseTestBase, IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "finbud-catedit-" + Guid.NewGuid().ToString("N"));

    public CategoryEditTests()
    {
        Directory.CreateDirectory(_dir);
        DatabaseClass.ConfigsPath = Path.Combine(_dir, "configs.json");
        DatabaseClass.OverridesPath = Path.Combine(_dir, "overrides.json");
        DatabaseClass.CategoriesPath = Path.Combine(_dir, "categories.json");
        Budget.BudgetPath = Path.Combine(_dir, "budget.json");
    }

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        Dispose();
    }

    private static void Load() => DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

    private static string[] FilterNames() => DatabaseClass.FilterConfigList.Select(f => f.EntityName).ToArray();

    /// <summary>
    /// Filters: Groceries (FRESHMART), Vehicle (ACME FUEL), Income (Wages), plus Snacks (FRESHMART) after them.
    /// Tree: Living > Groceries, Living > Food > Eat out. Overrides: row 3 -> Groceries, row 4 -> Living.
    /// Targets on Groceries and Living.
    /// </summary>
    private void Seed()
    {
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Eat out", PayeeRegexString = "CAFE", MemoRegexString = "" });
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Snacks", PayeeRegexString = "FRESHMART", MemoRegexString = "" });
        DatabaseClass.AddCategory("Living");
        DatabaseClass.AddCategory("Food", "Living");
        DatabaseClass.SetParent("Groceries", "Living");
        DatabaseClass.SetParent("Eat out", "Food");
        Tx(1, "2023-06-01", -50m, payee: "FRESHMART");
        Tx(2, "2023-06-02", -20m, payee: "CAFE ONE");
        Tx(3, "2023-06-03", -15m, payee: "MYSTERY SHOP");
        Tx(4, "2023-06-04", -35m, payee: "MYSTERY SHOP");
        Tx(5, "2023-06-05", 900m, memo: "Wages");
        Load();
        DatabaseClass.MoveByHand(DatabaseClass.RawTransactions[3], DatabaseClass.OtherDebit, "Groceries");
        DatabaseClass.MoveByHand(DatabaseClass.RawTransactions[4], DatabaseClass.OtherDebit, "Living");
        Budget.SetTarget("Groceries", 60m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Living", 200m, TargetFrequency.PerWeek, income: false);
        DatabaseClass.SerialiseConfigs();
    }

    private static void ReloadEverything()
    {
        DatabaseClass.FilterConfigList.Clear();
        DatabaseClass.DeserialiseConfigs();
        DatabaseClass.ResetOverrides();
        DatabaseClass.ResetCategories();
        Budget.Reset();
        DatabaseClass.Recategorise();
    }

    // ---------- rename ----------

    [Fact]
    public void Rename_UpdatesFiltersOverridesTreeAndTargets()
    {
        Seed();
        Assert.Equal("", DatabaseClass.RenameCategory("Groceries", "Supermarket"));

        Assert.Equal(new[] { "Supermarket", "Vehicle", "Income", "Eat out", "Snacks" }, FilterNames());   // order kept
        Assert.Equal("Supermarket", DatabaseClass.ManualOverrides[3]);
        Assert.Equal("Living", DatabaseClass.ParentOf("Supermarket"));
        Assert.Null(DatabaseClass.ParentOf("Groceries"));
        Assert.Equal(60m, Budget.TargetOf("Supermarket")!.Amount);
        Assert.Null(Budget.TargetOf("Groceries"));
        Assert.Equal("Supermarket", DatabaseClass.KeyMap[1]);          // rows moved in memory
        Assert.Equal("Supermarket", DatabaseClass.KeyMap[3]);
        Assert.DoesNotContain("Groceries", DatabaseClass.DatabaseItems.Keys);
        AssertConsistent();
    }

    [Fact]
    public void Rename_AParent_UpdatesChildrenAndDefinedList()
    {
        Seed();
        Assert.Equal("", DatabaseClass.RenameCategory("Living", "Household"));
        Assert.Equal("Household", DatabaseClass.ParentOf("Groceries"));
        Assert.Equal("Household", DatabaseClass.ParentOf("Food"));
        Assert.Contains("Household", DatabaseClass.DefinedCategories);
        Assert.DoesNotContain("Living", DatabaseClass.DefinedCategories);
        Assert.Equal("Household", DatabaseClass.ManualOverrides[4]);
        Assert.Equal(200m, Budget.TargetOf("Household")!.Amount);
    }

    [Fact]
    public void Rename_SavesAllFiles_AndReloadRoundTrips()
    {
        Seed();
        Assert.Equal("", DatabaseClass.RenameCategory("Groceries", "Supermarket"));
        ReloadEverything();
        Assert.Contains("Supermarket", FilterNames());
        Assert.DoesNotContain("Groceries", FilterNames());
        Assert.Equal("Supermarket", DatabaseClass.CategoryFor(DatabaseClass.RawTransactions[3]));
        Assert.Equal("Living", DatabaseClass.ParentOf("Supermarket"));
        Assert.Equal(60m, Budget.TargetOf("Supermarket")!.Amount);
        Assert.Equal("Supermarket", DatabaseClass.KeyMap[1]);
    }

    [Theory]
    [InlineData("Vehicle")]
    [InlineData("vehicle")]
    [InlineData("LIVING")]
    public void Rename_ToAnExistingName_IsRejected_CaseInsensitive(string newName)
    {
        Seed();
        Assert.Equal(DatabaseClass.AlreadyUsedMessage, DatabaseClass.RenameCategory("Groceries", newName));
        Assert.Contains("Groceries", FilterNames());
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));
    }

    [Fact]
    public void Rename_CaseOnlyChange_IsAllowed()
    {
        Seed();
        Assert.Equal("", DatabaseClass.RenameCategory("Groceries", "GROCERIES"));
        Assert.Contains("GROCERIES", FilterNames());
    }

    [Theory]
    [InlineData("OtherDebit", "Spare")]
    [InlineData("OtherIncome", "Spare")]
    [InlineData("Groceries", "OtherDebit")]
    [InlineData("Groceries", "otherincome")]
    [InlineData("Groceries", "  ")]
    [InlineData("Groceries", "Groceries")]
    [InlineData("Nowhere", "Spare")]
    public void Rename_Invalid_IsRejected_AndNothingChanges(string oldName, string newName)
    {
        Seed();
        var before = FilterNames();
        Assert.NotEqual("", DatabaseClass.RenameCategory(oldName, newName));
        Assert.Equal(before, FilterNames());
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));
    }

    // ---------- delete ----------

    [Fact]
    public void Delete_Merge_RepointsFiltersAndOverrides_KeepingOrder()
    {
        Seed();
        Assert.Equal("", DatabaseClass.DeleteCategory("Groceries", "Vehicle"));
        Assert.Equal(new[] { "Vehicle", "Vehicle", "Income", "Eat out", "Snacks" }, FilterNames());
        Assert.Equal("Vehicle", DatabaseClass.ManualOverrides[3]);
        Assert.Equal("Vehicle", DatabaseClass.KeyMap[1]);
        Assert.Equal("Vehicle", DatabaseClass.KeyMap[3]);
        Assert.Null(Budget.TargetOf("Groceries"));
        Assert.DoesNotContain("Groceries", DatabaseClass.AllCategoryNames());
        AssertConsistent();
    }

    [Fact]
    public void Delete_Merge_KeepsTheDestinationsOwnTarget()
    {
        Seed();
        Budget.SetTarget("Vehicle", 25m, TargetFrequency.PerWeek, income: false);
        Assert.Equal("", DatabaseClass.DeleteCategory("Groceries", "Vehicle"));
        Assert.Equal(25m, Budget.TargetOf("Vehicle")!.Amount);
    }

    [Fact]
    public void Delete_Uncategorised_RemovesFiltersAndOverrides_RowsFallThrough()
    {
        Seed();
        Assert.Equal("", DatabaseClass.DeleteCategory("Groceries", null));
        Assert.Equal(new[] { "Vehicle", "Income", "Eat out", "Snacks" }, FilterNames());
        Assert.False(DatabaseClass.ManualOverrides.ContainsKey(3));
        Assert.Equal("Snacks", DatabaseClass.KeyMap[1]);                   // next matching filter
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[3]);    // no filter: Other
        Assert.Equal("Living", DatabaseClass.KeyMap[4]);                    // other overrides untouched
        AssertConsistent();
    }

    [Fact]
    public void Delete_ChildrenMoveUpToTheParent_OrTopLevel()
    {
        Seed();
        Assert.Equal("", DatabaseClass.DeleteCategory("Food", "Groceries"));
        Assert.Equal("Living", DatabaseClass.ParentOf("Eat out"));           // Food's parent
        Assert.DoesNotContain("Food", DatabaseClass.DefinedCategories);

        Assert.Equal("", DatabaseClass.DeleteCategory("Living", null));
        Assert.Null(DatabaseClass.ParentOf("Groceries"));                   // Living was top level
        Assert.Null(DatabaseClass.ParentOf("Eat out"));
        Assert.Null(Budget.TargetOf("Living"));
        Assert.False(DatabaseClass.ManualOverrides.ContainsKey(4));
        Assert.Empty(DatabaseClass.CategoryParents);
    }

    [Fact]
    public void Delete_IntoADescendant_IsRejected()
    {
        Seed();
        Assert.NotEqual("", DatabaseClass.DeleteCategory("Living", "Eat out"));   // grandchild
        Assert.NotEqual("", DatabaseClass.DeleteCategory("Living", "Groceries"));
        Assert.NotEqual("", DatabaseClass.DeleteCategory("Living", "Living"));
        Assert.Equal("Living", DatabaseClass.ParentOf("Food"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));
    }

    [Theory]
    [InlineData("OtherDebit")]
    [InlineData("OtherIncome")]
    [InlineData("Nowhere")]
    public void Delete_BuiltInOrUnknown_IsRejected(string name)
    {
        Seed();
        Assert.NotEqual("", DatabaseClass.DeleteCategory(name, null));
    }

    [Fact]
    public void Delete_SavesAllFiles_AndReloadRoundTrips()
    {
        Seed();
        Assert.Equal("", DatabaseClass.DeleteCategory("Groceries", "Vehicle"));
        ReloadEverything();
        Assert.DoesNotContain("Groceries", FilterNames());
        Assert.Equal("Vehicle", DatabaseClass.KeyMap[3]);
        Assert.Null(DatabaseClass.ParentOf("Groceries"));
        Assert.Null(Budget.TargetOf("Groceries"));
    }

    // ---------- backup ----------

    [Fact]
    public void Backup_FolderIsCreated_WithTheFiles_BeforeTheChange()
    {
        Seed();
        string configsBefore = File.ReadAllText(DatabaseClass.ConfigsPath);
        Assert.Equal("", DatabaseClass.DeleteCategory("Groceries", null));

        var folders = Directory.GetDirectories(Path.Combine(_dir, "backups"));
        var folder = Assert.Single(folders);
        Assert.EndsWith("-delete", folder);
        Assert.Equal(Path.GetFileName(folder), DatabaseClass.LastBackupFolder);
        foreach (var name in new[] { "configs.json", "overrides.json", "categories.json", "budget.json" })
            Assert.True(File.Exists(Path.Combine(folder, name)), name);
        Assert.Equal(configsBefore, File.ReadAllText(Path.Combine(folder, "configs.json")));
        Assert.Contains("Groceries", File.ReadAllText(Path.Combine(folder, "overrides.json")));
    }

    [Fact]
    public void Backup_TwoEditsInOneSecond_GetSeparateFolders()
    {
        Seed();
        Assert.Equal("", DatabaseClass.RenameCategory("Groceries", "Supermarket"));
        Assert.Equal("", DatabaseClass.RenameCategory("Supermarket", "Shop"));
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(_dir, "backups")).Length);
    }

    [Fact]
    public void Backup_Failure_AbortsWithNothingChanged()
    {
        Seed();
        File.WriteAllText(Path.Combine(_dir, "backups"), "not a folder");   // the backup folder can't be made
        string configsBefore = File.ReadAllText(DatabaseClass.ConfigsPath);

        string error = DatabaseClass.RenameCategory("Groceries", "Supermarket");

        Assert.Contains("nothing was changed", error);
        Assert.Contains("Groceries", FilterNames());
        Assert.Equal("Groceries", DatabaseClass.ManualOverrides[3]);
        Assert.Equal("Living", DatabaseClass.ParentOf("Groceries"));
        Assert.NotNull(Budget.TargetOf("Groceries"));
        Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
        Assert.Equal(configsBefore, File.ReadAllText(DatabaseClass.ConfigsPath));
        Assert.NotEqual("", DatabaseClass.DeleteCategory("Groceries", null));
    }

    [Fact]
    public void SaveFailure_IsReported_WithTheBackupFolder()
    {
        Seed();
        string tmp = Path.GetFullPath(DatabaseClass.CategoriesPath) + ".tmp";
        Directory.CreateDirectory(tmp);   // categories.json's temp file can't be written
        try
        {
            string result = DatabaseClass.RenameCategory("Groceries", "Supermarket");
            Assert.NotEqual("", result);
            Assert.Contains("backups/" + DatabaseClass.LastBackupFolder, result);
            Assert.Contains(DatabaseClass.LastBackupFolder, SafeFile.Warning);
        }
        finally
        {
            Directory.Delete(tmp);
        }
    }

    [Fact]
    public void Backup_FolderAtAFilePath_AbortsWithNothingChanged()
    {
        Seed();
        File.Delete(DatabaseClass.CategoriesPath);
        Directory.CreateDirectory(DatabaseClass.CategoriesPath);   // exists but can't be copied
        try
        {
            string configsBefore = File.ReadAllText(DatabaseClass.ConfigsPath);
            string error = DatabaseClass.RenameCategory("Groceries", "Supermarket");

            Assert.Contains("nothing was changed", error);
            Assert.Contains("Groceries", FilterNames());
            Assert.Equal("Groceries", DatabaseClass.ManualOverrides[3]);
            Assert.NotNull(Budget.TargetOf("Groceries"));
            Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
            Assert.Equal(configsBefore, File.ReadAllText(DatabaseClass.ConfigsPath));
        }
        finally
        {
            Directory.Delete(DatabaseClass.CategoriesPath);
        }
    }

    [Fact]
    public void Backup_MissingFile_IsSkipped()
    {
        Seed();
        File.Delete(DatabaseClass.OverridesPath);
        Assert.Equal("", DatabaseClass.RenameCategory("Vehicle", "Car"));
        Assert.False(File.Exists(Path.Combine(_dir, "backups", DatabaseClass.LastBackupFolder, "overrides.json")));
    }

    // ---------- usage / events ----------

    [Fact]
    public void Usage_CountsFiltersOverridesRowsChildrenAndTarget()
    {
        Seed();
        var living = DatabaseClass.CategoryUsage("Living");
        Assert.Equal(0, living.Filters);
        Assert.Equal(1, living.Overrides);
        Assert.Equal(4, living.Rows);         // own row 4 + Groceries 1,3 + Eat out 2
        Assert.Equal(2, living.Children);
        Assert.True(living.HasTarget);

        var groceries = DatabaseClass.CategoryUsage("Groceries");
        Assert.Equal(1, groceries.Filters);
        Assert.Equal(1, groceries.Overrides);
        Assert.Equal(2, groceries.Rows);
        Assert.Equal(0, groceries.Children);
    }

    [Fact]
    public void Edits_RaiseCategoryEdited_ForWindowsToFollow()
    {
        Seed();
        var seen = new List<(string, string?)>();
        void Handler(string o, string? n) => seen.Add((o, n));
        DatabaseClass.CategoryEdited += Handler;
        try
        {
            DatabaseClass.RenameCategory("Food", "Dining");
            DatabaseClass.DeleteCategory("Dining", null);
            DatabaseClass.RenameCategory("Nowhere", "X");   // rejected: no event
        }
        finally
        {
            DatabaseClass.CategoryEdited -= Handler;
        }
        Assert.Equal(new (string, string?)[] { ("Food", "Dining"), ("Dining", null) }, seen);
    }

    [Fact]
    public void MoveToOptions_ExcludeTheCategoryAndItsDescendants()
    {
        Seed();
        var options = DatabaseClass.MoveToOptions("Living");
        Assert.DoesNotContain("Living", options);
        Assert.DoesNotContain("Food", options);
        Assert.DoesNotContain("Eat out", options);
        Assert.DoesNotContain("Groceries", options);
        Assert.Contains("Vehicle", options);
        Assert.Contains(DatabaseClass.OtherDebit, options);

        var food = DatabaseClass.MoveToOptions("Food");
        Assert.Contains("Living", food);       // its parent is fine
        Assert.DoesNotContain("Eat out", food);
    }

    [Fact]
    public void UnsavedFilterEdits_AreDetected()
    {
        Seed();
        Assert.False(DatabaseClass.FiltersHaveUnsavedEdits());
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "New", PayeeRegexString = "X", MemoRegexString = "" });
        Assert.True(DatabaseClass.FiltersHaveUnsavedEdits());
    }
}
