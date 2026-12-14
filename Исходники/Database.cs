using System.Data;
using System.Data.Common;
using System.Data.Entity.Core.EntityClient;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Obuv;

internal sealed class Row(string[] values)
{
    public string this[int i] => values[i];
    public int Int(int i) => int.Parse(values[i], CultureInfo.InvariantCulture);
    public long Long(int i) => long.Parse(values[i], CultureInfo.InvariantCulture);
}

internal sealed class Database : IDisposable
{
    private readonly EntityConnection model;
    private readonly SqlConnection connection;
    private SqlTransaction? transaction;

    public Database()
    {
        model = ObuvModel.Connect();
        connection = (SqlConnection)model.StoreConnection;
        try
        {
            model.Open();
            Query("SET XACT_ABORT ON; SET LOCK_TIMEOUT 4000;");
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    // Вход читает пользователей и роли через наборы сущностей из EDMX.
    public Row? FindUser(string login)
    {
        using var command = model.CreateCommand();
        command.CommandTimeout = 8;
        command.CommandText = """
            SELECT u.role_id, u.full_name, r.name, u.password_salt, u.password_hash
            FROM ObuvEntities.Users AS u
            INNER JOIN ObuvEntities.Roles AS r ON r.id = u.role_id
            WHERE u.[login] = @login
            """;
        command.Parameters.Add(new EntityParameter("login", DbType.String) { Value = login });
        using var reader = command.ExecuteReader(CommandBehavior.SequentialAccess);
        return ReadRows(reader).SingleOrDefault();
    }

    // Каталог и операции сохранения используют обычные команды ADO.NET на том же подключении.
    public List<Row> Query(string sql, params object?[] parameters)
    {
        using SqlCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        command.CommandTimeout = 8;
        for (int i = 0; i < parameters.Length; i++)
        {
            string name = $"@p{i}";
            if (parameters[i] is null)
                command.Parameters.Add(name, SqlDbType.NVarChar, 1).Value = DBNull.Value;
            else
                command.Parameters.AddWithValue(name, parameters[i]!);
        }

        using SqlDataReader reader = command.ExecuteReader();
        return ReadRows(reader);
    }

    private static List<Row> ReadRows(DbDataReader reader)
    {
        var rows = new List<Row>();
        while (reader.Read())
        {
            var values = new string[reader.FieldCount];
            for (int i = 0; i < values.Length; i++)
                values[i] = reader.GetValue(i) switch
                {
                    DBNull => "",
                    DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    object value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
                };
            rows.Add(new Row(values));
        }
        return rows;
    }

    public void Write(Action action)
    {
        using SqlTransaction pending = connection.BeginTransaction(IsolationLevel.Serializable);
        transaction = pending;
        try
        {
            action();
            pending.Commit();
        }
        finally
        {
            transaction = null;
        }
    }

    public void Dispose() => model.Dispose();
}

internal sealed record Session(int Role, string Name, string RoleName)
{
    public bool CanSearch => Role is 1 or 2;
    public bool IsAdmin => Role == 1;
    public static Session Guest => new(0, "Гость", "Гость");
}

internal sealed record Choice(int Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed class Shop(Database db)
{
    public Session? SignIn(string login, string password)
    {
        Row? row = db.FindUser(login);
        if (row is null)
            return null;
        byte[] expected = Convert.FromHexString(row[4]);
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Convert.FromHexString(row[3]),
            210_000, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(actual, expected) ? new Session(row.Int(0), row[1], row[2]) : null;
    }

    public List<Row> Catalog() => db.Query("""
        SELECT id, article, name, category, description, manufacturer, supplier, price_kopecks, unit,
               stock, discount, photo_path, size_min, size_max,
               (SELECT STRING_AGG(CONVERT(nvarchar(max), shoe_size), N', ') WITHIN GROUP (ORDER BY shoe_size)
                FROM product_stock WHERE product_id = catalog.id)
        FROM catalog ORDER BY id
        """);

    // Сначала отбираем товары по поставщику и поиску, затем сортируем по общему остатку.
    public static List<Row> Filter(List<Row> catalog, string query, string? supplier, int sort)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = catalog.Where(row => supplier is null || row[6] == supplier)
            .Where(row => words.All(word => new[] { row[1], row[2], row[3], row[4], row[5], row[6], row[8], row[14],
                $"{row[12]}-{row[13]}" }.Any(field => field.Contains(word, StringComparison.OrdinalIgnoreCase))));
        return sort switch
        {
            1 => matches.OrderBy(row => row.Long(9)).ToList(),
            2 => matches.OrderByDescending(row => row.Long(9)).ToList(),
            _ => matches.ToList()
        };
    }

    public List<Choice> Options(string list)
    {
        string sql = list switch
        {
            "categories" => "SELECT id, name FROM categories ORDER BY name",
            "manufacturers" => "SELECT id, name FROM manufacturers ORDER BY name",
            "suppliers" => "SELECT id, name FROM suppliers ORDER BY name",
            "units" => "SELECT id, name FROM units ORDER BY name",
            "users" => "SELECT id, full_name FROM users ORDER BY full_name",
            "pickup_points" => "SELECT id, address FROM pickup_points ORDER BY id",
            "order_statuses" => "SELECT id, name FROM order_statuses ORDER BY name",
            _ => throw new ArgumentOutOfRangeException(nameof(list))
        };
        return db.Query(sql).Select(row => new Choice(row.Int(0), row[1])).ToList();
    }

    public Row Product(int id) => db.Query("""
        SELECT article, name, category_id, description, manufacturer_id, supplier_id, price_kopecks,
               unit_id, discount, photo_path, size_min, size_max FROM products WHERE id = @p0
        """, id).SingleOrDefault() ?? throw new InvalidOperationException("Товар уже удалён. Вернитесь в список товаров.");

    public List<Row> Stock(int id) => db.Query("SELECT shoe_size, quantity FROM product_stock WHERE product_id = @p0 ORDER BY shoe_size", id);

    public bool HasOrders(int id) => db.Query("SELECT TOP (1) 1 FROM order_items WHERE product_id = @p0", id).Count != 0;

    public void SaveProduct(Session session, int? id, object?[] fields, List<(int Size, int Quantity)> stock, string? oldPhoto)
    {
        RequireAdmin(session);
        db.Write(() =>
        {
            if (db.Query("SELECT 1 FROM products WHERE article = @p0 AND id <> @p1", fields[0], id ?? 0).Count != 0)
                throw new InvalidOperationException("Такой артикул уже есть. Укажите уникальный артикул.");
            int key = id ?? NextId("products");
            if (id is null)
                db.Query("INSERT INTO products VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12)", [key, .. fields]);
            else
            {
                _ = Product(key);
                db.Query("""
                    UPDATE products SET article=@p0, name=@p1, category_id=@p2, manufacturer_id=@p3, supplier_id=@p4, unit_id=@p5,
                           price_kopecks=@p6, discount=@p7, description=@p8, photo_path=@p9, size_min=@p10, size_max=@p11 WHERE id=@p12
                    """, [.. fields, key]);
                db.Query("DELETE FROM product_stock WHERE product_id = @p0", key);
            }
            foreach (var item in stock)
                db.Query("INSERT INTO product_stock VALUES (@p0, @p1, @p2)", key, item.Size, item.Quantity);
        });
        if (oldPhoto != fields[9] as string)
            RemoveUnusedPhoto(oldPhoto);
    }

    public void DeleteProduct(Session session, int id)
    {
        RequireAdmin(session);
        string photo = "";
        db.Write(() =>
        {
            if (HasOrders(id))
                throw new InvalidOperationException("Товар входит в заказ. Удаление невозможно, пока существует связанная позиция заказа.");
            photo = Product(id)[9];
            db.Query("DELETE FROM products WHERE id = @p0", id);
        });
        RemoveUnusedPhoto(photo);
    }

    private void RemoveUnusedPhoto(string? relative)
    {
        if (string.IsNullOrEmpty(relative) || relative == "assets/picture.png")
            return;
        try
        {
            if (db.Query("SELECT TOP (1) 1 FROM products WHERE photo_path = @p0", relative).Count == 0)
            {
                string path = Assets.Resolve(relative);
                if (Path.GetDirectoryName(path) == Assets.Folder)
                    File.Delete(path);
            }
        }
        catch (Exception e) when (e is SqlException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Ui.Info("Изменения сохранены. Удалить старое фото автоматически не удалось.", "Очистка фотографии");
        }
    }

    public List<Row> Orders(Session session)
    {
        RequireStaff(session);
        return db.Query("""
            SELECT o.id, o.ordered_on, o.delivery_on, p.address, s.name,
              (SELECT STRING_AGG(CONVERT(nvarchar(max), t.article), N', ') WITHIN GROUP (ORDER BY t.article)
               FROM order_items i JOIN products t ON t.id = i.product_id WHERE i.order_id = o.id)
            FROM orders o JOIN pickup_points p ON p.id=o.pickup_point_id
            JOIN order_statuses s ON s.id=o.status_id ORDER BY o.id
            """);
    }

    public Row Order(Session session, int id)
    {
        RequireStaff(session);
        return db.Query("SELECT ordered_on, delivery_on, pickup_point_id, customer_id, pickup_code, status_id FROM orders WHERE id=@p0", id)
            .SingleOrDefault() ?? throw new InvalidOperationException("Заказ уже удалён. Вернитесь в список заказов.");
    }

    public List<Row> OrderItems(Session session, int id)
    {
        RequireStaff(session);
        return db.Query("""
            SELECT p.article, i.quantity, p.name FROM order_items i JOIN products p ON p.id=i.product_id
            WHERE i.order_id = @p0 ORDER BY p.article
            """, id);
    }

    public void SaveOrder(Session session, int? id, object?[] fields, List<(string Article, int Quantity)> items)
    {
        RequireAdmin(session);
        db.Write(() =>
        {
            int key = id ?? NextId("orders");
            if (id is null)
                db.Query("INSERT INTO orders VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)", [key, .. fields]);
            else
            {
                _ = Order(session, key);
                db.Query("UPDATE orders SET ordered_on=@p0, delivery_on=@p1, pickup_point_id=@p2, customer_id=@p3, pickup_code=@p4, status_id=@p5 WHERE id=@p6",
                    [.. fields, key]);
                db.Query("DELETE FROM order_items WHERE order_id = @p0", key);
            }
            foreach (var item in items)
            {
                Row? product = db.Query("SELECT id FROM products WHERE article = @p0", item.Article).SingleOrDefault();
                if (product is null)
                    throw new InvalidOperationException($"Артикул «{item.Article}» отсутствует. Выберите товар из справочника.");
                db.Query("INSERT INTO order_items VALUES (@p0, @p1, @p2)", key, product.Int(0), item.Quantity);
            }
        });
    }

    public void DeleteOrder(Session session, int id)
    {
        RequireAdmin(session);
        db.Query("DELETE FROM orders WHERE id = @p0", id);
    }

    private int NextId(string table) => db.Query(table == "products"
        ? "SELECT COALESCE(MAX(id), 0) + 1 FROM products WITH (UPDLOCK, HOLDLOCK)"
        : "SELECT COALESCE(MAX(id), 0) + 1 FROM orders WITH (UPDLOCK, HOLDLOCK)")[0].Int(0);

    private static void RequireAdmin(Session session)
    {
        if (!session.IsAdmin)
            throw new InvalidOperationException("Изменять данные может только администратор.");
    }

    private static void RequireStaff(Session session)
    {
        if (!session.CanSearch)
            throw new InvalidOperationException("Просматривать заказы могут менеджер и администратор.");
    }
}
