using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Obuv;

public partial class MainWindow : Window
{
    private readonly Shop shop;
    private List<Row> catalog = [];
    private Session current = Session.Guest;

    internal MainWindow(Shop shop)
    {
        this.shop = shop;
        InitializeComponent();
        Icon = Assets.Picture("assets/Icon.ico");
        NavLogo.Source = Assets.Picture("assets/Icon.png");
        StockSort.ItemsSource = new Choice[] { new(0, "По умолчанию"), new(1, "По возрастанию"), new(2, "По убыванию") };
        ShowLogin();
        Loaded += (_, _) => LoginField.Focus();
    }

    private void ShowLogin()
    {
        current = Session.Guest;
        WorkspaceView.Visibility = Visibility.Collapsed;
        LoginView.Visibility = Visibility.Visible;
        Title = "Вход в систему — ООО «Обувь»";
        LoginField.Clear();
        PasswordField.Clear();
        LoginField.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        if (string.IsNullOrWhiteSpace(LoginField.Text) || PasswordField.Password.Length == 0)
            throw new InvalidOperationException("Введите логин и пароль. Для входа без учётной записи откройте каталог как гость.");
        Session session = shop.SignIn(LoginField.Text.Trim(), PasswordField.Password)
            ?? throw new InvalidOperationException("Логин или пароль указан неверно. Проверьте данные и повторите вход.");
        BeginSession(session);
    });

    private void Guest_Click(object sender, RoutedEventArgs e) => Ui.Guard(() => BeginSession(Session.Guest));
    private void Logout_Click(object sender, RoutedEventArgs e) => ShowLogin();

    // После входа показываем разделы и действия, доступные текущей роли.
    private void BeginSession(Session session)
    {
        List<Choice> suppliers = session.CanSearch ? [new(0, "Все поставщики"), .. shop.Options("suppliers")] : [];
        SearchField.Clear();
        Ui.Select(SupplierFilter, suppliers);
        StockSort.SelectedIndex = 0;
        current = session;
        RefreshCatalog();
        ProfileName.Text = session.Name;
        OrdersTab.Visibility = session.CanSearch ? Visibility.Visible : Visibility.Collapsed;
        Filters.Visibility = OrdersTab.Visibility;
        AddProductButton.Visibility = session.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        AddOrderButton.Visibility = AddProductButton.Visibility;
        LoginView.Visibility = Visibility.Collapsed;
        WorkspaceView.Visibility = Visibility.Visible;
        PasswordField.Clear();
        ShowCatalog();
    }

    private void Catalog_Click(object sender, RoutedEventArgs e) => Ui.Guard(() =>
    {
        RefreshCatalog();
        ShowCatalog();
    });

    private void ShowCatalog()
    {
        Title = "Каталог товаров — ООО «Обувь»";
        CatalogView.Visibility = Visibility.Visible;
        OrdersView.Visibility = Visibility.Collapsed;
    }

    // Изменение поиска, поставщика или сортировки сразу обновляет каталог.
    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (current.CanSearch && WorkspaceView?.Visibility == Visibility.Visible)
            Ui.Guard(RenderCatalog);
    }

    // При входе и после изменений перечитываем товары из базы.
    private void RefreshCatalog()
    {
        catalog = shop.Catalog();
        RenderCatalog();
    }

    // Применяем выбранные параметры к загруженным товарам и обновляем карточки.
    private void RenderCatalog()
    {
        string? supplierName = SupplierFilter.SelectedItem is Choice { Id: > 0 } supplier ? supplier.Name : null;
        int sort = StockSort.SelectedValue as int? ?? 0;
        var matches = current.CanSearch ? Shop.Filter(catalog, SearchField.Text, supplierName, sort) : catalog;
        Products.ItemsSource = matches.Select(row => new ProductCard(row, current.IsAdmin)).ToList();
        Empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CatalogScroll.ScrollToTop();
    }

    private void OpenProduct_Click(object sender, RoutedEventArgs e)
    {
        if (current.IsAdmin && sender is Button { DataContext: ProductCard item })
            Ui.Guard(() => EditProduct(item.Id));
    }

    private void AddProduct_Click(object sender, RoutedEventArgs e) => Ui.Guard(() => EditProduct(null));

    private void EditProduct(int? id)
    {
        if (!current.IsAdmin)
            throw new InvalidOperationException("Изменять товары может только администратор.");
        // Модальное окно блокирует родительское, пока товар редактируется.
        var editor = new ProductEditor(shop, current, id) { Owner = this };
        editor.ShowDialog();
        if (editor.Saved)
            RefreshCatalog();
    }

    private void Orders_Click(object sender, RoutedEventArgs e) => Ui.Guard(ShowOrders);

    private void ShowOrders()
    {
        Orders.ItemsSource = shop.Orders(current).Select(row => new OrderCard(row)).ToList();
        Title = "Заказы — ООО «Обувь»";
        CatalogView.Visibility = Visibility.Collapsed;
        OrdersView.Visibility = Visibility.Visible;
    }

    private void OpenOrder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: OrderCard order })
            Ui.Guard(() => OpenOrder(order.Id));
    }

    private void AddOrder_Click(object sender, RoutedEventArgs e) => Ui.Guard(() => OpenOrder(null));

    private void OpenOrder(int? id)
    {
        var dialog = new OrderEditor(shop, current, id) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Saved)
            ShowOrders();
    }
}

internal sealed class ProductCard(Row row, bool canEdit)
{
    public int Id => row.Int(0);
    public string Heading => $"{row[3]} | {row[2]}";
    public string Description => row[4];
    public string Manufacturer => row[5];
    public string Supplier => row[6];
    public string Unit => row[8];
    public string Stock => OutOfStock ? "0 (нет на складе)" : row[9];
    public string Discount => $"{row[10]}%";
    public string OldPrice => Ui.Money(row.Long(7) / 100m);
    public string Price => Ui.Money(row.Long(7) / 100m * (100 - row.Int(10)) / 100);
    public bool CanEdit => canEdit;
    public bool HasDiscount => row.Int(10) > 0;
    public bool HighlightPrice => HasDiscount && (HighDiscount || OutOfStock);
    public bool OutOfStock => row.Long(9) == 0;
    public bool HighDiscount => !OutOfStock && row.Int(10) > 15;
    public BitmapSource Picture { get; } = Assets.Picture(row[11]);
}

internal sealed class OrderCard(Row row)
{
    public int Id => row.Int(0);
    public string Heading => row[5].Length > 0 ? $"Заказ № {Id}. Артикулы: {row[5]}" : $"Заказ № {Id}";
    public string Ordered => $"Дата заказа: {Ui.DateText(row[1])}";
    public string Delivery => Ui.DateText(row[2]);
    public string Address => $"Адрес пункта выдачи: {row[3]}";
    public string Status => $"Статус заказа: {row[4]}";
}
