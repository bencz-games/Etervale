using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PristonTale.Contracts.Characters;
using PristonTale.Persistence.Abstractions.Accounts;
using PristonTale.Persistence.Abstractions.Security;

namespace PristonTale.Persistence.Sqlite;

// Trusted, offline SQLite worlds only. No network endpoint and no account credentials in the file.
public static class LocalAccountTransfer
{
    public const string Schema = "priston.universal/2";
    public const int MaxFileBytes = 16 * 1024 * 1024;
    private const int DatabaseVersion = 40;
    public const int CatalogVersion = 1;
    private static readonly string[] CharacterColumns =
        ("name slot job_code level exp money brood strength spirit talent agility health stat_points " +
        "life mana stamina field_id pos_x pos_z model_name model_name2 face_index tier hair_index size_level " +
        "inventory equipment skills quests premium created_at last_played_at starter_gifts_received help_pet help_pet_hidden").Split(' ');
    private static readonly string[] WarehouseColumns = ["money", "revision", "items"];
    private static readonly HashSet<string> TextColumns = new(StringComparer.Ordinal)
        { "name", "model_name", "model_name2", "inventory", "equipment", "skills", "quests", "premium", "created_at", "last_played_at", "items" };
    private static readonly HashSet<string> JsonColumns = new(StringComparer.Ordinal)
        { "inventory", "equipment", "skills", "quests", "premium", "items" };

    public static void RequireNoPendingSaves(string journal)
    {
        if (Directory.Exists(journal) && Directory.EnumerateFiles(journal).Any())
        {
            throw new InvalidOperationException("Pending save journal: start and gracefully stop the source world before transferring.");
        }
    }

    public static void CreateAccount(string path, string user, string password)
    {
        ValidateNewCredentials(user, password);
        using var db = Open(path);
        using var tx = db.BeginTransaction();
        InsertAccount(db, tx, user, password);
        tx.Commit();
    }

    public static byte[] Export(string path, string user, string password)
    {
        using var db = Open(path, readOnly: true);
        using var tx = db.BeginTransaction(deferred: true);
        long id;
        using (var cmd = Command(db, tx, "SELECT id,password_hash,is_blocked FROM accounts WHERE user_id=$user", ("$user", user)))
        using (var reader = cmd.ExecuteReader())
        {
            if (!reader.Read() || reader.GetInt64(2) != 0 || !PasswordHasher.Verify(password, reader.GetString(1)))
            {
                throw new InvalidOperationException("Invalid credentials or blocked account.");
            }
            id = reader.GetInt64(0);
        }
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", Schema);
            writer.WriteString("kind", "etervale-native-sqlite");
            writer.WriteNumber("databaseVersion", DatabaseVersion);
            writer.WriteNumber("catalogVersion", CatalogVersion);
            WriteRows(writer, db, tx, "characters", CharacterColumns, id, " ORDER BY slot");
            WriteRows(writer, db, tx, "warehouses", WarehouseColumns, id);
            writer.WriteEndObject();
        }
        tx.Commit();
        if (output.Length > MaxFileBytes)
        {
            throw new InvalidDataException("Account backup exceeds 16 MiB.");
        }
        return output.ToArray();
    }

    public static byte[] ReadFile(Stream input)
    {
        using var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + count > MaxFileBytes)
            {
                throw new InvalidDataException("Account backup exceeds 16 MiB.");
            }
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    public static int Import(string path, byte[] bytes, string newUser, string newPassword)
    {
        ValidateNewCredentials(newUser, newPassword);
        if (bytes.Length == 0 || bytes.Length > MaxFileBytes)
        {
            throw new InvalidDataException("Invalid account backup size.");
        }
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;
        RequireKeys(root, ["schema", "kind", "databaseVersion", "catalogVersion", "characters", "warehouses"]);
        if (root.GetProperty("schema").GetString() != Schema || root.GetProperty("kind").GetString() != "etervale-native-sqlite" || root.GetProperty("databaseVersion").GetInt32() != DatabaseVersion)
        {
            throw new InvalidDataException("Unsupported native account format. Legacy priston.universal/1 requires the existing staged importer.");
        }
        var characters = ReadRows(root, "characters", CharacterColumns, CharacterSlots.Maximum);
        var warehouses = ReadRows(root, "warehouses", WarehouseColumns, 1);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slots = new HashSet<int>();
        foreach (var row in characters)
        {
            var name = row.GetProperty("name").GetString()!;
            int slot = row.GetProperty("slot").GetInt32();
            if (!CharacterNames.IsValidLength(name) || name != name.Trim() || name.Any(char.IsControl) || !names.Add(name)
                || slot < 0 || slot >= CharacterSlots.Maximum || !slots.Add(slot)
                || !Enum.IsDefined((PlayerClass)row.GetProperty("job_code").GetInt32())
                || row.GetProperty("level").GetInt32() < 1 || row.GetProperty("money").GetInt64() < 0)
                throw new InvalidDataException("Invalid character name, slot, class, level or money.");
        }
        using var db = Open(path);
        using var tx = db.BeginTransaction();
        if (root.GetProperty("catalogVersion").GetInt32() != CatalogVersion)
        {
            throw new InvalidDataException("Different catalog version. Use a compatible world catalog.");
        }
        foreach (var name in names)
        {
            using var check = Command(db, tx, "SELECT 1 FROM characters WHERE name=$name COLLATE NOCASE LIMIT 1", ("$name", name));
            if (check.ExecuteScalar() is not null)
            {
                throw new InvalidOperationException("Character already exists: " + name);
            }
        }
        var itemIds = new HashSet<Guid>();
        foreach (var row in characters)
        {
            AddOwnedIds(row.GetProperty("inventory").GetString()!, itemIds);
            AddOwnedIds(row.GetProperty("equipment").GetString()!, itemIds);
        }
        foreach (var row in warehouses)
        {
            AddOwnedIds(row.GetProperty("items").GetString()!, itemIds);
        }
        if (itemIds.Count != 0)
        {
            using var cmd = Command(db, tx, "SELECT inventory FROM characters UNION ALL SELECT equipment FROM characters UNION ALL SELECT items FROM warehouses");
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var existing = new HashSet<Guid>();
                AddOwnedIds(reader.GetString(0), existing);
                if (existing.Overlaps(itemIds))
                {
                    throw new InvalidOperationException("An imported item identity already exists in this world.");
                }
            }
        }
        long id = InsertAccount(db, tx, newUser, newPassword);
        foreach (var row in characters)
        {
            InsertRow(db, tx, "characters", CharacterColumns, row, id);
        }
        foreach (var row in warehouses)
        {
            InsertRow(db, tx, "warehouses", WarehouseColumns, row, id);
        }
        tx.Commit();
        return characters.Length;
    }

    private static SqliteConnection Open(string path, bool readOnly = false)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Local world database is missing. Provision the world first.");
        }
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path), Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            ForeignKeys = true, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT MAX(Version) FROM VersionInfo";
            if (Convert.ToInt64(cmd.ExecuteScalar()) != DatabaseVersion)
            {
                throw new InvalidDataException("Unsupported database schema. Prepare a schema-40 world first.");
            }
            cmd.CommandText =
                "SELECT EXISTS(SELECT 1 FROM items) AND " +
                "EXISTS(SELECT 1 FROM item_definitions) AND " +
                "EXISTS(SELECT 1 FROM fields)";
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
            {
                throw new InvalidDataException("World catalog is empty.");
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static void ValidateNewCredentials(string user, string password) =>
        AccountRegistration.Validate(user, password);

    private static long InsertAccount(SqliteConnection db, SqliteTransaction tx, string user, string password)
    {
        using (var check = Command(db, tx, "SELECT 1 FROM accounts WHERE user_id=$user COLLATE NOCASE LIMIT 1", ("$user", user)))
            if (check.ExecuteScalar() is not null)
            {
                throw new InvalidOperationException("Destination account already exists.");
            }
        using var cmd = Command(db, tx, "INSERT INTO accounts(user_id,password_hash) VALUES($user,$hash) RETURNING id",
            ("$user", user), ("$hash", PasswordHasher.Hash(password)));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }
        return cmd;
    }

    private static void WriteRows(Utf8JsonWriter writer, SqliteConnection db, SqliteTransaction tx, string table,
        string[] columns, long id, string order = "")
    {
        using var cmd = Command(db, tx, $"SELECT {string.Join(',', columns)} FROM {table} WHERE account_id=$id{order}", ("$id", id));
        using var reader = cmd.ExecuteReader();
        writer.WriteStartArray(table);
        while (reader.Read())
        {
            writer.WriteStartObject();
            for (int i = 0; i < columns.Length; i++)
            {
                writer.WritePropertyName(columns[i]);
                WriteValue(writer, reader.GetValue(i));
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteValue(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case DBNull:
                writer.WriteNullValue();
                break;
            case long integer:
                writer.WriteNumberValue(integer);
                break;
            case double real:
                writer.WriteNumberValue(real);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            default:
                throw new InvalidDataException("Unsupported SQLite storage type.");
        }
    }

    private static void AddOwnedIds(string json, HashSet<Guid> identities)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == 0 ||
            root.ValueKind == JsonValueKind.Object && !root.EnumerateObject().MoveNext()) return;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var version) || version.GetInt32() != 1 ||
            !root.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Unsupported saved item state.");
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("InstanceId", out var key) || !key.TryGetGuid(out var id) || id == Guid.Empty || !identities.Add(id))
            {
                throw new InvalidDataException("Invalid or duplicated owned item identity.");
            }
        }
    }

    private static void RequireKeys(JsonElement element, string[] keys)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Expected JSON object.");
        }
        var actual = element.EnumerateObject().Select(p => p.Name).ToArray();
        if (actual.Length != keys.Length || !actual.ToHashSet(StringComparer.Ordinal).SetEquals(keys))
        {
            throw new InvalidDataException("Unexpected or missing backup fields.");
        }
    }

    private static JsonElement[] ReadRows(JsonElement root, string table, string[] columns, int max)
    {
        var array = root.GetProperty(table);
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > max)
        {
            throw new InvalidDataException("Invalid row count: " + table);
        }
        var rows = array.EnumerateArray().ToArray();
        foreach (var row in rows)
        {
            RequireKeys(row, columns);
            foreach (var column in columns)
            {
                _ = ReadValue(row.GetProperty(column), column);
            }
        }
        return rows;
    }

    private static object ReadValue(JsonElement value, string column)
    {
        if (column == "last_played_at" && value.ValueKind == JsonValueKind.Null)
        {
            return DBNull.Value;
        }
        if (TextColumns.Contains(column))
        {
            var text = value.GetString() ?? throw new InvalidDataException("Null value: " + column);
            if (JsonColumns.Contains(column))
            {
                using var nested = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
                if (nested.RootElement.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
                {
                    throw new InvalidDataException("Invalid saved state: " + column);
                }
            }
            return text;
        }
        if (column is "pos_x" or "pos_z")
        {
            double real = value.GetDouble();
            if (!double.IsFinite(real) || Math.Abs(real) > float.MaxValue)
            {
                throw new InvalidDataException("Invalid position.");
            }
            return real;
        }
        return value.GetInt64();
    }

    private static void InsertRow(SqliteConnection db, SqliteTransaction tx, string table, string[] columns, JsonElement row, long id)
    {
        var parameters = columns.Select((column, i) => ($"$p{i}", ReadValue(row.GetProperty(column), column))).ToArray();
        using var cmd = Command(db, tx, $"INSERT INTO {table}(account_id,{string.Join(',', columns)}) VALUES($id,{string.Join(',', parameters.Select(p => p.Item1))})", parameters);
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Insert failed: " + table);
        }
    }
}
