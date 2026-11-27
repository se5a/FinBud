
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using JsonSerializer = System.Text.Json.JsonSerializer;

public struct RawTransactions
{
    public int UniqueID;
    public DateTime DateTime;
    public string TranType;
    public string Payee;
    public string Memo;
    public decimal Amount;
}

public struct DatabaseItem
{
    public DateTime FirstDateTime;
    public DateTime LastDateTime;
    public string EntityName;
    public int TotalCount;
    public decimal TotalAmount;
    public decimal YearAverage;
    public decimal MonthAverage;
    public decimal WeekAverage;
    public int[] IDArray;

}
public struct ItemConfig
{
    public string EntityName;
    public string PayeeRegexString;
    public string MemoRegexString;
    /// <summary>
    /// Match case-insensitively. Set for filters created or edited in the app and for the shipped default
    /// filters; configs.json files saved before this field existed load as false and keep their original
    /// case-sensitive behaviour.
    /// </summary>
    public bool IgnoreCase;
}



public static partial class DatabaseClass
{
    public static Dictionary<int, RawTransactions> RawTransactions = new Dictionary<int, RawTransactions>();
    public static Dictionary<int, string> KeyMap = new Dictionary<int, string>();
    public static Dictionary<string, DatabaseItem> DatabaseItems = new Dictionary<string, DatabaseItem>();
    public static List<ItemConfig> FilterConfigList = new List<ItemConfig>();

    /// <summary>Outcome of an import, so the UI/tests can see what was skipped instead of an exception.</summary>
    public struct ImportResult
    {
        public int Imported;
        public int Duplicates;
        public int Skipped;
        public List<string> Errors;
    }

    /// <summary>
    /// Forget everything loaded so far (used by tests). Filters and manual overrides are kept unless
    /// asked: overrides are the user's saved hand moves and must survive a re-import. The category
    /// tree is kept unless asked too.
    /// </summary>
    public static void Clear(bool clearFilters = false, bool clearOverrides = false, bool clearCategories = false)
    {
        RawTransactions.Clear();
        KeyMap.Clear();
        DatabaseItems.Clear();
        if (clearFilters)
            FilterConfigList.Clear();
        if (clearOverrides)
            ResetOverrides();
        if (clearCategories)
            ResetCategories();
    }

    public static List<string[]> ReadCSV(FileInfo selectedItem)
    {
        if (!File.Exists(selectedItem.FullName))
            return new List<string[]>();
        // detectEncodingFromByteOrderMarks strips a UTF-8 BOM; ParseCsvLine also tolerates one.
        using var reader = new StreamReader(selectedItem.FullName, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return ReadCSV(reader);
    }

    public static List<string[]> ReadCSV(TextReader reader)
    {
        var rawItems = new List<string[]>();
        string? line;
        bool first = true;
        while ((line = reader.ReadLine()) != null)
        {
            if (first)
            {
                line = line.TrimStart('\uFEFF');
                first = false;
            }
            rawItems.Add(ParseCsvLine(line));
        }
        return rawItems;
    }

    /// <summary>
    /// Split one CSV line on commas, ignoring commas inside double quotes. Surrounding quotes are
    /// removed and "" inside a quoted field becomes ". Quote state starts fresh on every line and
    /// there is no field length limit.
    /// </summary>
    public static string[] ParseCsvLine(string line)
    {
        var values = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                values.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }
        values.Add(field.ToString());
        return values.ToArray();
    }

    // ASB exports dates as dd/MM/yyyy; also accept unambiguous ISO-style dates.
    private static readonly string[] DateFormats =
    {
        "dd/MM/yyyy", "d/M/yyyy", "yyyy/MM/dd", "yyyy-MM-dd",
    };

    public static bool TryParseDate(string text, out DateTime date)
    {
        return DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces, out date);
    }

    public static bool TryParseAmount(string text, out decimal amount)
    {
        // Invariant culture: '.' is the decimal point whatever the machine locale; thousands
        // separators and a leading sign are allowed (e.g. "-1,234.56").
        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    public static ImportResult ProcessToRawTransactions(List<string[]> rawCSV)
    {
        int datetimeColomn = 0;
        int IDColomn = 1;
        int TranTypeColomn = 2;
        int payeeColomn = 4;
        int memoColomn = 5;
        int amountColomn = 6;

        var result = new ImportResult { Errors = new List<string>() };
        int lineNo = 0;
        foreach (var item in rawCSV)
        {
            lineNo++;
            if (item.Length < amountColomn + 1)
                continue; // preamble/blank lines: not enough columns, ignore.
            if (item[datetimeColomn].Trim().TrimStart('\uFEFF').Equals("Date", StringComparison.OrdinalIgnoreCase))
                continue; // header row

            if (!TryParseDate(item[datetimeColomn], out var date)
                || !int.TryParse(item[IDColomn].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                || !TryParseAmount(item[amountColomn], out var amount))
            {
                result.Skipped++;
                result.Errors.Add($"line {lineNo}: could not parse date/id/amount");
                continue;
            }

            RawTransactions transaction = new RawTransactions()
            {
                DateTime = date,
                UniqueID = id,
                TranType = item[TranTypeColomn],
                Payee = item[payeeColomn],
                Memo = item[memoColomn],
                Amount = amount
            };
            if (RawTransactions.ContainsKey(transaction.UniqueID))
            {
                //need to handle this somehow, for now we're going to ignore it, it *should* be exactly the same item.
                result.Duplicates++;
            }
            else
            {
                RawTransactions.Add(transaction.UniqueID, transaction);
                result.Imported++;
            }
        }
        return result;
    }

    /// <summary>Where the filters are saved; set to the per-user data folder by <see cref="DataFolder.Use"/> (tests point it elsewhere).</summary>
    public static string ConfigsPath = "configs.json";

    /// <summary>
    /// Load the filters from configs.json, or, when there is none, use the default filters shipped in
    /// <see cref="FinBud.DefaultSeed"/> (in memory; they are saved with the next filter change).
    /// </summary>
    public static void CreateDefultConfig()
    {
        if(File.Exists(ConfigsPath))
        {
            DeserialiseConfigs();
            return;
        }
        FilterConfigList.AddRange(FinBud.DefaultSeed.Filters());
    }

    public static ImportResult ProcessRawItems(List<string[]> rawItems)
    {
        return ProcessToRawTransactions(rawItems);
    }

    public const string OtherDebit = "OtherDebit";
    public const string OtherIncome = "OtherIncome";

    /// <summary>
    /// Categorise rows: a manual override (hand move, see <see cref="ManualOverrides"/>) wins; otherwise
    /// the first matching filter; otherwise OtherIncome/OtherDebit.
    /// </summary>
    public static void CreateDatabase(RawTransactions[] rawTransactions)
    {
        foreach (RawTransactions item in rawTransactions)
            AddItemToDatabase(item, CategoryFor(item));
    }

    /// <summary>Where a row belongs: its manual override if it has one, else what the filters give.</summary>
    public static string CategoryFor(RawTransactions item)
    {
        EnsureOverridesLoaded();
        if (ManualOverrides.TryGetValue(item.UniqueID, out var category) && !string.IsNullOrEmpty(category))
            return category;
        return FilterCategoryFor(item);
    }

    /// <summary>What the filters alone give for a row (first match wins), ignoring manual overrides.</summary>
    public static string FilterCategoryFor(RawTransactions item)
    {
        if(FilterConfigList.Count == 0)
            CreateDefultConfig();
        for (int i = 0; i < FilterConfigList.Count; i++)
        {
            if (FilterMatches(item, FilterConfigList[i]))
                return FilterConfigList[i].EntityName;
        }
        return item.Amount > 0 ? OtherIncome : OtherDebit;
    }

    /// <summary>
    /// Longest a single filter regex may run against one payee or memo. A catastrophic pattern such as
    /// <c>(a+)+$</c> can otherwise take seconds per row and freeze the UI.
    /// </summary>
    public static readonly TimeSpan FilterMatchTimeout = TimeSpan.FromMilliseconds(100);

    private static RegexOptions FilterOptions(ItemConfig config) =>
        config.IgnoreCase ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.None;

    /// <summary>
    /// Like <see cref="FilterMatches"/>, but a regex that runs past <see cref="FilterMatchTimeout"/>
    /// throws <see cref="RegexMatchTimeoutException"/> instead of counting as no match.
    /// </summary>
    public static bool FilterMatchesOrThrow(RawTransactions tx, ItemConfig config)
    {
        var options = FilterOptions(config);
        return Regex.IsMatch(tx.Payee ?? "", config.PayeeRegexString ?? "", options, FilterMatchTimeout)
            && Regex.IsMatch(tx.Memo ?? "", config.MemoRegexString ?? "", options, FilterMatchTimeout);
    }

    /// <summary>
    /// Does <paramref name="config"/> match <paramref name="tx"/>? Both the payee and the memo pattern
    /// must match; an empty (or null) pattern matches everything. Case-sensitive unless
    /// <see cref="ItemConfig.IgnoreCase"/> is set. Used by CreateDatabase (import, new filters) and,
    /// via <see cref="FilterMatchesOrThrow"/>, the editor preview, so the preview shows what
    /// categorisation would do. A regex that times out (<see cref="FilterMatchTimeout"/>) counts as
    /// no match. Throws ArgumentException for an invalid pattern (check with <see cref="ValidateFilter"/> first).
    /// </summary>
    public static bool FilterMatches(RawTransactions tx, ItemConfig config)
    {
        try
        {
            return FilterMatchesOrThrow(tx, config);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Every loaded transaction <paramref name="config"/> matches, in date order (for the editor preview).
    /// Throws <see cref="RegexMatchTimeoutException"/> if the pattern times out on any row, so the
    /// preview can show that as an error.
    /// </summary>
    public static List<RawTransactions> FindFilterMatches(ItemConfig config)
    {
        return RawTransactions.Values
            .Where(tx => FilterMatchesOrThrow(tx, config))
            .OrderBy(tx => tx.DateTime).ThenBy(tx => tx.UniqueID)
            .ToList();
    }

    // Inputs that make common catastrophic patterns (nested quantifiers like (a+)+$, (\w+\s?)*$, (\d+)*x$)
    // backtrack exponentially: a long run of one kind of character followed by one that doesn't fit.
    private static readonly string[] SlowPatternProbes =
    {
        new string('a', 30) + "!", new string('A', 30) + "!", new string('1', 30) + "!",
        string.Concat(Enumerable.Repeat("ab ", 12)) + "!", new string(' ', 30) + "!",
    };

    /// <summary>
    /// "" if the filter can be saved, otherwise a message for the user: a name is required, at least
    /// one of the payee/memo patterns must be non-empty (an all-empty filter would match every row),
    /// both patterns must be valid regexes, and neither may time out (<see cref="FilterMatchTimeout"/>)
    /// on the loaded payees/memos or on a few inputs known to trip catastrophic patterns. The probe is
    /// a heuristic: a slow pattern it misses still only times out (no match) during categorisation.
    /// </summary>
    public static string ValidateFilter(ItemConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.EntityName))
            return "Name is required.";
        if (string.IsNullOrWhiteSpace(config.PayeeRegexString) && string.IsNullOrWhiteSpace(config.MemoRegexString))
            return "Enter a payee or memo pattern (an empty filter would match every row).";
        Regex memo, payee;
        try
        {
            var options = FilterOptions(config);
            memo = new Regex(config.MemoRegexString ?? "", options, FilterMatchTimeout);
            payee = new Regex(config.PayeeRegexString ?? "", options, FilterMatchTimeout);
        }
        catch (ArgumentException e)
        {
            return "Invalid regex: " + e.Message;
        }
        try
        {
            foreach (var probe in SlowPatternProbes)
            {
                memo.IsMatch(probe);
                payee.IsMatch(probe);
            }
            foreach (var tx in RawTransactions.Values)
            {
                memo.IsMatch(tx.Memo ?? "");
                payee.IsMatch(tx.Payee ?? "");
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return "Pattern is too slow (timed out); avoid nested repeats like (a+)+.";
        }
        return "";
    }

    /// <summary>
    /// Write an edited filter back to FilterConfigList[<paramref name="index"/>]. The edit becomes
    /// case-insensitive (<see cref="ItemConfig.IgnoreCase"/>). Returns "" on success or the validation
    /// message (nothing is changed then). Existing categorisation is not re-run; Save Filters persists it.
    /// </summary>
    public static string UpdateFilter(int index, ItemConfig edited)
    {
        if (index < 0 || index >= FilterConfigList.Count)
            return "That filter no longer exists.";
        string error = ValidateFilter(edited);
        if (error != "")
            return error;
        edited.IgnoreCase = true;
        FilterConfigList[index] = edited;
        return "";
    }

    // FX card purchases end in " at 0.5848*" (sometimes with no space before "at").
    private static readonly Regex FxSuffix = new(@"\s*at\s+0\.\d+\*\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // Chain branches: "SOMESHOP NZ/17 BRANCH TOWN" -> "SOMESHOP".
    private static readonly Regex BranchSuffix = new(@"\s+NZ/\d+\b.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DcFromPrefix = new(@"^D/C\s+FROM\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Group key for "similar" payees: strips a <c>D/C FROM</c> prefix, an FX <c>at 0.####*</c> suffix and
    /// a <c>NZ/&lt;store no&gt; …</c> branch suffix, trims, and upper-cases. Nothing else is merged, so
    /// location-first names ("TOWN FOOD BAR" vs "TOWN FUELSTOP") and <c>PMT TO &lt;acct&gt;</c> payees stay
    /// distinct. The result is always a substring of the original payee (ignoring case).
    /// </summary>
    public static string NormalisePayee(string? payee)
    {
        if (string.IsNullOrWhiteSpace(payee))
            return "";
        string s = payee.Trim();
        s = DcFromPrefix.Replace(s, "");
        s = FxSuffix.Replace(s, "");
        s = BranchSuffix.Replace(s, "");
        return s.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Other loaded rows with the same normalised payee as <paramref name="moved"/> that are not already
    /// in <paramref name="targetCategory"/> (the moved row itself is excluded). Empty if the payee
    /// normalises to "". Date order.
    /// </summary>
    public static List<RawTransactions> FindSimilar(RawTransactions moved, string targetCategory)
    {
        string key = NormalisePayee(moved.Payee);
        if (key == "")
            return new List<RawTransactions>();
        return RawTransactions.Values
            .Where(tx => tx.UniqueID != moved.UniqueID
                         && NormalisePayee(tx.Payee) == key
                         && !(KeyMap.TryGetValue(tx.UniqueID, out var cat) && cat == targetCategory))
            .OrderBy(tx => tx.DateTime).ThenBy(tx => tx.UniqueID)
            .ToList();
    }

    /// <summary>
    /// Move exactly the given rows (e.g. the matches shown in the hint bar) into
    /// <paramref name="targetCategory"/>, recording each as a manual override (saved once at the end).
    /// Rows that are gone or already there are skipped. Returns how many rows moved.
    /// </summary>
    public static int ApplyToSimilar(IEnumerable<int> ids, string targetCategory)
    {
        int moved = 0;
        foreach (var id in ids.Distinct().ToList())
        {
            if (!RawTransactions.TryGetValue(id, out var tx) || !KeyMap.TryGetValue(id, out var from) || from == targetCategory)
                continue;
            MoveItemInDatabase(tx, from, targetCategory);
            RecordOverride(tx, targetCategory);
            moved++;
        }
        if (moved > 0)
            SaveOverrides();
        return moved;
    }

    /// <summary>
    /// A starting payee pattern for a filter covering <paramref name="payee"/>'s group: the normalised
    /// payee, regex-escaped (spaces left readable). Meant for a case-insensitive filter.
    /// </summary>
    public static string SuggestPayeePattern(string? payee)
    {
        string key = NormalisePayee(payee);
        return key == "" ? "" : Regex.Escape(key).Replace("\\ ", " ");
    }

    /// <summary>Move one transaction from category <paramref name="from"/> to <paramref name="too"/>.</summary>
    public static void MoveItemInDatabase(RawTransactions item, string from, string too)
    {
        if (from == too)
            return;
        RemoveItemFromDatabase(item, from);
        AddItemToDatabase(item, too);
    }

    public static void RemoveItemFromDatabase(RawTransactions item, string from)
    {
        if (!DatabaseItems.ContainsKey(from))
            return;
        var oldItem = DatabaseItems[from];
        var idlist = oldItem.IDArray.ToList();
        if (!idlist.Remove(item.UniqueID))
            return;
        // Free the id so AddItemToDatabase will accept it again (otherwise moved rows vanished).
        if (KeyMap.TryGetValue(item.UniqueID, out var mapped) && mapped == from)
            KeyMap.Remove(item.UniqueID);

        if (idlist.Count == 0)
        {
            DatabaseItems.Remove(from);
            return;
        }

        DateTime first = DateTime.MaxValue;
        DateTime last = DateTime.MinValue;
        foreach (var id in idlist)
        {
            var date = RawTransactions[id].DateTime;
            if (date < first) first = date;
            if (date > last) last = date;
        }
        
        DatabaseItem newItem = new DatabaseItem()
        {
            EntityName = from,
            TotalCount = oldItem.TotalCount - 1,
            TotalAmount = oldItem.TotalAmount - item.Amount,
            FirstDateTime = first,
            LastDateTime = last,
            IDArray = idlist.ToArray()
        };
        newItem.WeekAverage = WeekAverage(newItem);
        DatabaseItems[from] = newItem;
    }
    public static void AddItemToDatabase(RawTransactions item, string entityName)
    {
        if(KeyMap.ContainsKey(item.UniqueID))
            return;
        KeyMap.Add(item.UniqueID, entityName);
        DatabaseItem newItem;
        if (DatabaseItems.ContainsKey(entityName))
        {
            var oldItem = DatabaseItems[entityName];
            var idlist = new List<int>();
            idlist.AddRange(oldItem.IDArray);
            idlist.Add(item.UniqueID);
            newItem = new DatabaseItem()
            {
                EntityName = entityName,
                TotalCount = oldItem.TotalCount + 1,
                TotalAmount = oldItem.TotalAmount + item.Amount,
                // min/max, not first/last added: imports aren't necessarily in date order
                FirstDateTime = item.DateTime < oldItem.FirstDateTime ? item.DateTime : oldItem.FirstDateTime,
                LastDateTime = item.DateTime > oldItem.LastDateTime ? item.DateTime : oldItem.LastDateTime,
                IDArray = idlist.ToArray()
            };
        }
        else
        {
            newItem = new DatabaseItem()
            {
                EntityName = entityName,
                TotalCount = 1,
                TotalAmount = item.Amount,
                FirstDateTime = item.DateTime,
                LastDateTime = item.DateTime,
                IDArray = new []{item.UniqueID}
            };
        }
        newItem.WeekAverage = WeekAverage(newItem);
        DatabaseItems[entityName] = newItem;
    }

    /// <summary>
    /// Average amount per week over the category's date range. The range counts both end days and is
    /// at least one week, so a single day (or a few days) no longer divides by zero / blows up.
    /// </summary>
    public static decimal WeekAverage(DatabaseItem item)
    {
        double days = (item.LastDateTime.Date - item.FirstDateTime.Date).TotalDays + 1;
        double weeks = Math.Max(1.0, days / 7.0);
        return item.TotalAmount / (decimal)weeks;
    }

    /// <summary>
    /// Add a new filter and re-run categorisation for everything currently in OtherDebit/OtherIncome,
    /// so matching rows move into the new category (and non-matching ones go back, not vanish).
    /// The new filter is case-insensitive.
    /// </summary>
    public static void AddFilterAndReapply(ItemConfig newConfig)
    {
        // Overridden rows in Other* keep their override: CreateDatabase checks ManualOverrides first.
        newConfig.IgnoreCase = true; // filters made in the app match case-insensitively
        FilterConfigList.Add(newConfig);

        var otherItems = new List<RawTransactions>();
        foreach (var key in new[] { OtherDebit, OtherIncome })
        {
            if (!DatabaseItems.TryGetValue(key, out var other))
                continue;
            foreach (var id in other.IDArray)
            {
                otherItems.Add(RawTransactions[id]);
                KeyMap.Remove(id);
            }
            DatabaseItems.Remove(key);
        }
        CreateDatabase(otherItems.ToArray());
    }

    private static readonly JsonSerializerSettings _settings = new()
    {
        Formatting = Formatting.Indented,
        ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
    };
    /// <summary>Save the filters to configs.json safely. Returns false (with a warning) if it couldn't be saved.</summary>
    public static bool SerialiseConfigs()
    {
        string filename = ConfigsPath;
        string jsonStr = Newtonsoft.Json.JsonConvert.SerializeObject(FilterConfigList, Formatting.Indented);
        return SafeFile.Save(filename, jsonStr);
    }

    public static void DeserialiseConfigs()
    {
        string fileName = ConfigsPath;
        string rawString = File.ReadAllText(fileName);
        FilterConfigList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<ItemConfig>>(rawString) ?? new List<ItemConfig>();
    }
}