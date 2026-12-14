using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Obuv;

public partial class ProductEditor : Window
{
    private readonly Shop shop;
    private readonly Session session;
    private readonly int? id;
    private readonly string oldPhoto;
    private readonly ObservableCollection<StockLine> stock = [];
    private BitmapSource? pendingPhoto;
    private string? photoPath;
    internal bool Saved { get; private set; }

    internal ProductEditor(Shop shop, Session session, int? id)
    {
        this.shop = shop;
        this.session = session;
        this.id = id;
        InitializeComponent();
        // При редактировании заполняем форму из базы, при добавлении используем значения по умолчанию.
        Row? row = id is int key ? shop.Product(key) : null;
        Heading.Text = row is null ? "Добавление товара" : "Редактирование товара";
        Title = $"{Heading.Text} — ООО «Обувь»";
        Icon = Assets.Picture("assets/Icon.ico");
        Profile.Text = session.Name;
        ProductIdGroup.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteButton.Visibility = ProductIdGroup.Visibility;
        IdField.Text = id?.ToString() ?? "";
        ArticleField.Text = row?[0] ?? "";
        NameField.Text = row?[1] ?? "";
        DescriptionField.Text = row?[3] ?? "";
        PriceField.Text = ((row?.Long(6) ?? 0L) / 100m).ToString("0.00", Ui.Russian);
        DiscountField.Text = row?[8] ?? "0";
        MinField.Text = row?[10] ?? "36";
        MaxField.Text = row?[11] ?? "41";
        Ui.Select(CategoryField, shop.Options("categories"), row?.Int(2));
        Ui.Select(MakerField, shop.Options("manufacturers"), row?.Int(4));
        Ui.Select(SupplierField, shop.Options("suppliers"), row?.Int(5));
        Ui.Select(UnitField, shop.Options("units"), row?.Int(7));
        oldPhoto = row?[9] ?? "";
        photoPath = oldPhoto.Length > 0 ? oldPhoto : null;
        Photo.Source = Assets.Picture(photoPath);
        StockItems.ItemsSource = stock;
        if (id is int existing)
        {
            foreach (Row item in shop.Stock(existing))
                AddStock(item[0], item[1]);
        }
        else
            AddStock("40", "0");
        UpdateTotal();
    }

    internal void SetPhoto(BitmapSource image)
    {
        pendingPhoto = Assets.Limit(image);
        Photo.Source = pendingPhoto;
    }

    private void ChoosePhoto_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        var picker = new OpenFileDialog
        {
            Title = "Выбор фотографии товара", CheckFileExists = true,
            Filter = "Изображения (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
        };
        if (picker.ShowDialog(this) != true)
            return;
        try { SetPhoto(Assets.Load(picker.FileName)); }
        catch (Exception problem) when (problem is ArgumentException or IOException or FormatException or NotSupportedException)
        {
            throw new InvalidOperationException("Фото открыть не удалось. Выберите исправный файл JPEG, PNG или BMP.");
        }
    });

    private void ClearPhoto_Click(object sender, RoutedEventArgs e)
    {
        pendingPhoto = null;
        photoPath = null;
        Photo.Source = Assets.Picture(null);
    }

    private void AddStock_Click(object sender, RoutedEventArgs e) => AddStock("", "0");

    private void AddStock(string size, string quantity)
    {
        var line = new StockLine(size, quantity);
        line.PropertyChanged += AmountChanged;
        stock.Add(line);
        UpdateTotal();
    }

    private void RemoveStock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StockLine line })
        {
            line.PropertyChanged -= AmountChanged;
            stock.Remove(line);
            UpdateTotal();
        }
    }

    private void AmountChanged(object? sender, PropertyChangedEventArgs e) => UpdateTotal();

    // Общий остаток складывается из количеств по каждому размеру.
    private void UpdateTotal() => StockTotal.Text = $"На складе: {stock.Sum(line =>
        int.TryParse(line.Quantity, out int amount) && amount >= 0 ? (long)amount : 0L)}";

    private void Save_Click(object sender, RoutedEventArgs e) => Ui.Guard(Save);

    private void Save()
    {
        string article = Ui.Required(ArticleField, "Артикул", 60);
        string productName = Ui.Required(NameField, "Наименование товара", 180);
        string description = Ui.Required(DescriptionField, "Описание товара", 2000);
        if (!decimal.TryParse(PriceField.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out decimal amount) || amount < 0 || amount > 999_999_999 || decimal.Round(amount, 2) != amount)
            throw new InvalidOperationException("Введите цену от 0 до 999 999 999 ₽. Допускается не больше двух знаков после запятой.");
        int discount = Number(DiscountField, "Скидка", 0, 100);
        int minimum = Number(MinField, "Размерный ряд от", 1, 100);
        int maximum = Number(MaxField, "Размерный ряд до", minimum, 100);
        var sizes = new List<(int Size, int Quantity)>();
        HashSet<int> usedSizes = [];
        for (int i = 0; i < stock.Count; i++)
        {
            StockLine line = stock[i];
            if (!int.TryParse(line.Size, out int size) || size < minimum || size > maximum)
                throw new InvalidOperationException($"Укажите целый размер от {minimum} до {maximum} в строке {i + 1}.");
            if (!int.TryParse(line.Quantity, out int quantity) || quantity < 0)
                throw new InvalidOperationException($"Укажите целое неотрицательное количество в строке {i + 1}.");
            if (!usedSizes.Add(size))
                throw new InvalidOperationException($"Размер {size} указан дважды. Объедините остатки в одной строке.");
            sizes.Add((size, quantity));
        }

        // Новое фото сохраняется в assets, а в базу записывается относительный путь.
        string? path = photoPath;
        string? created = null;
        if (pendingPhoto is not null)
        {
            path = $"assets/product-{Guid.NewGuid():N}.png";
            created = Assets.Resolve(path);
        }

        try
        {
            object?[] fields = [article, productName, Ui.ChoiceId(CategoryField), Ui.ChoiceId(MakerField),
                Ui.ChoiceId(SupplierField), Ui.ChoiceId(UnitField), (long)(amount * 100), discount, description, path, minimum, maximum];
            if (created is not null)
                Assets.SavePng(pendingPhoto!, created);
            shop.SaveProduct(session, id, fields, sizes, oldPhoto);
        }
        catch
        {
            if (created is not null)
            {
                try { File.Delete(created); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
        Saved = true;
        Close();
    }

    private static int Number(TextBox field, string name, int min, int max)
    {
        if (int.TryParse(field.Text, out int value) && value >= min && value <= max)
            return value;
        field.Focus();
        throw new InvalidOperationException($"В поле «{name}» введите целое число от {min} до {max}.");
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        int key = id ?? throw new InvalidOperationException("Сначала сохраните товар.");
        if (shop.HasOrders(key))
            throw new InvalidOperationException("Товар входит в заказ. Удаление невозможно, пока существует связанная позиция заказа.");
        if (!Ui.Confirm($"Удалить товар «{NameField.Text}» ({ArticleField.Text})? Восстановить запись из приложения будет невозможно."))
            return;
        shop.DeleteProduct(session, key);
        Saved = true;
        Close();
    });

    private void Back_Click(object sender, RoutedEventArgs e) => Close();

    internal sealed class StockLine(string size, string quantity) : INotifyPropertyChanged
    {
        public string Size { get; set; } = size;
        public string Quantity
        {
            get => quantity;
            set
            {
                quantity = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Quantity)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
