using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Obuv;

public partial class OrderEditor : Window
{
    private readonly Shop shop;
    private readonly Session session;
    private readonly int? id;
    private readonly bool originallyMissingDate;
    private readonly ObservableCollection<OrderLine> items = [];
    public IReadOnlyList<OrderOption> ProductOptions { get; }
    internal bool Saved { get; private set; }

    internal OrderEditor(Shop shop, Session session, int? id)
    {
        this.shop = shop;
        this.session = session;
        this.id = id;
        if (id is null && !session.IsAdmin)
            throw new InvalidOperationException("Добавлять заказы может только администратор.");
        ProductOptions = shop.Catalog().Select(row => new OrderOption(row[1], $"{row[1]} — {row[2]}")).ToList();
        InitializeComponent();
        Row? row = id is int number ? shop.Order(session, number) : null;
        Heading.Text = row is null ? "Добавление заказа"
            : session.IsAdmin ? $"Редактирование заказа № {id}" : $"Просмотр заказа № {id}";
        Title = $"{Heading.Text} — ООО «Обувь»";
        Icon = Assets.Picture("assets/Icon.ico");
        originallyMissingDate = row is not null && row[0].Length == 0;
        OrderedField.Text = InputDate(row?[0], row is null);
        DeliveryField.Text = InputDate(row?[1], row is null);
        CodeField.Text = row?[4] ?? "";
        Ui.Select(PickupField, shop.Options("pickup_points"), row?.Int(2));
        Ui.Select(CustomerField, shop.Options("users"), row?.Int(3));
        Ui.Select(StatusField, shop.Options("order_statuses"), row?.Int(5));
        OrderItems.ItemsSource = items;
        if (id is int key)
        {
            foreach (Row item in shop.OrderItems(session, key))
                items.Add(new OrderLine(item[0], item[1], session.IsAdmin));
        }
        else
            items.Add(new OrderLine(null, "1", true));

        // Менеджер просматривает заказ, администратор может его изменить.
        OrderedField.IsReadOnly = DeliveryField.IsReadOnly = CodeField.IsReadOnly = !session.IsAdmin;
        PickupField.IsEnabled = CustomerField.IsEnabled = StatusField.IsEnabled = session.IsAdmin;
        SaveButton.Visibility = AddItemButton.Visibility = session.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.Visibility = session.IsAdmin && id.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string InputDate(string? value, bool today)
    {
        if (today)
            return DateTime.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(value) ? "" : Ui.DateText(value);
    }

    private static DateOnly ParseDate(TextBox field, string title)
    {
        if (DateOnly.TryParseExact(field.Text.Trim(), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day))
            return day;
        field.Focus();
        throw new InvalidOperationException($"Укажите корректную дату в поле «{title}» в формате ДД.ММ.ГГГГ.");
    }

    // Проверяем даты, код получения и позиции перед сохранением заказа.
    private void Save_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        DateOnly? start = originallyMissingDate && string.IsNullOrWhiteSpace(OrderedField.Text)
            ? null : ParseDate(OrderedField, "Дата заказа");
        DateOnly end = ParseDate(DeliveryField, "Дата выдачи");
        if (start > end)
            throw new InvalidOperationException("Дата выдачи должна быть не раньше даты заказа.");
        string code = Ui.Required(CodeField, "Код получения", 20);
        if (code.Any(c => !char.IsAsciiDigit(c)))
            throw new InvalidOperationException("Код получения должен состоять из цифр.");
        var lines = new List<(string Article, int Quantity)>();
        HashSet<string> usedArticles = [];
        for (int i = 0; i < items.Count; i++)
        {
            OrderLine line = items[i];
            if (string.IsNullOrEmpty(line.Article) || !int.TryParse(line.Quantity, out int quantity) || quantity <= 0)
                throw new InvalidOperationException($"Выберите товар и укажите целое количество больше нуля в строке {i + 1}.");
            if (!usedArticles.Add(line.Article))
                throw new InvalidOperationException($"Товар {line.Article} повторяется. Укажите его общее количество в одной строке.");
            lines.Add((line.Article, quantity));
        }
        if (lines.Count == 0)
            throw new InvalidOperationException("Добавьте хотя бы один товар в состав заказа.");
        shop.SaveOrder(session, id, [start?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Ui.ChoiceId(PickupField), Ui.ChoiceId(CustomerField),
            code, Ui.ChoiceId(StatusField)], lines);
        Saved = true;
        Close();
    });

    private void Delete_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        int key = id ?? throw new InvalidOperationException("Сначала сохраните заказ.");
        if (!Ui.Confirm($"Удалить заказ № {key} вместе с его позициями? Восстановить запись из приложения будет невозможно."))
            return;
        shop.DeleteOrder(session, key);
        Saved = true;
        Close();
    });

    private void AddItem_Click(object sender, RoutedEventArgs e) => items.Add(new OrderLine(null, "1", true));

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: OrderLine item })
            items.Remove(item);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Close();

    public sealed record OrderOption(string Article, string Name);

    internal sealed class OrderLine(string? article, string quantity, bool canEdit)
    {
        public string? Article { get; set; } = article;
        public string Quantity { get; set; } = quantity;
        public bool CanEdit => canEdit;
        public bool ReadOnly => !canEdit;
    }
}
