-- SQL Server / SSMS. База ООО «Обувь», перенос из рабочей SQLite-базы.
-- Повторный запуск оставляет существующие пользовательские таблицы без изменений.
USE [master];
GO
IF DB_ID(N'Obuv') IS NULL
    EXEC(N'CREATE DATABASE [Obuv];');
GO
USE [Obuv];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'Obuv'
    THROW 51000, N'Скрипт должен выполняться в базе Obuv.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @lock int;
    EXEC @lock = sys.sp_getapplock @Resource = N'Obuv import', @LockMode = N'Exclusive', @LockTimeout = 10000;
    IF @lock < 0
        THROW 51004, N'Другой сеанс выполняет импорт.', 1;
    IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
        OR OBJECT_ID(N'dbo.catalog') IS NOT NULL
        THROW 51001, N'База Obuv уже содержит пользовательские объекты.', 1;


    CREATE TABLE dbo.[roles] (
        id int PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[users] (
        id int PRIMARY KEY,
        role_id int NOT NULL REFERENCES dbo.roles(id),
        full_name nvarchar(300) NOT NULL,
        login nvarchar(320) COLLATE Cyrillic_General_100_CI_AS NOT NULL UNIQUE,
        password_salt char(32) NOT NULL,
        password_hash char(64) NOT NULL
    );

    CREATE TABLE dbo.[suppliers] (
        id int PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[manufacturers] (
        id int PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[categories] (
        id int PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[units] (
        id int PRIMARY KEY, name nvarchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[products] (
        id int PRIMARY KEY,
        article nvarchar(60) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE,
        name nvarchar(180) NOT NULL,
        category_id int NOT NULL REFERENCES dbo.categories(id),
        manufacturer_id int NOT NULL REFERENCES dbo.manufacturers(id),
        supplier_id int NOT NULL REFERENCES dbo.suppliers(id),
        unit_id int NOT NULL REFERENCES dbo.units(id),
        price_kopecks bigint NOT NULL CHECK (price_kopecks >= 0),
        discount int NOT NULL CHECK (discount BETWEEN 0 AND 100),
        description nvarchar(max) NOT NULL,
        photo_path nvarchar(400) NULL,
        size_min int NOT NULL CHECK (size_min > 0),
        size_max int NOT NULL,
        CHECK (size_max >= size_min)
    );

    CREATE TABLE dbo.[product_stock] (
        product_id int NOT NULL REFERENCES dbo.products(id) ON DELETE CASCADE,
        shoe_size int NOT NULL CHECK (shoe_size > 0),
        quantity int NOT NULL CHECK (quantity >= 0),
        PRIMARY KEY (product_id, shoe_size)
    );

    CREATE TABLE dbo.[pickup_points] (
        id int PRIMARY KEY, address nvarchar(400) NOT NULL
    );

    CREATE TABLE dbo.[order_statuses] (
        id int PRIMARY KEY, name nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.[orders] (
        id int PRIMARY KEY,
        ordered_on date NULL,
        delivery_on date NOT NULL,
        pickup_point_id int NOT NULL REFERENCES dbo.pickup_points(id),
        customer_id int NOT NULL REFERENCES dbo.users(id),
        pickup_code nvarchar(20) NOT NULL,
        status_id int NOT NULL REFERENCES dbo.order_statuses(id),
        CHECK (ordered_on IS NULL OR delivery_on >= ordered_on)
    );

    CREATE TABLE dbo.[order_items] (
        order_id int NOT NULL REFERENCES dbo.orders(id) ON DELETE CASCADE,
        product_id int NOT NULL REFERENCES dbo.products(id) ON DELETE NO ACTION,
        quantity int NOT NULL CHECK (quantity > 0),
        PRIMARY KEY (order_id, product_id)
    );

    CREATE INDEX ix_order_items_product ON dbo.order_items(product_id);
    CREATE INDEX ix_products_supplier ON dbo.products(supplier_id);
    EXEC(N'CREATE VIEW dbo.catalog AS
        SELECT p.*, c.name AS category, m.name AS manufacturer, s.name AS supplier, u.name AS unit,
            COALESCE((SELECT SUM(CONVERT(bigint, quantity)) FROM dbo.product_stock WHERE product_id = p.id), 0) AS stock
        FROM dbo.products AS p
        JOIN dbo.categories AS c ON c.id = p.category_id
        JOIN dbo.manufacturers AS m ON m.id = p.manufacturer_id
        JOIN dbo.suppliers AS s ON s.id = p.supplier_id
        JOIN dbo.units AS u ON u.id = p.unit_id;');


    INSERT INTO dbo.[roles] ([id], [name]) VALUES
        (1, N'Администратор'),
        (2, N'Менеджер'),
        (3, N'Авторизованный клиент');

    INSERT INTO dbo.[users] ([id], [role_id], [full_name], [login], [password_salt], [password_hash]) VALUES
        (1, 1, N'Никифорова Весения Николаевна', N'94d5ous@gmail.com', N'f5333b0148e4b94880197309e1deecdb', N'1fa7f2906682559f2be052f2296e52678dea51a5e958903cfbe27d418e5ca337'),
        (2, 1, N'Сазонов Руслан Германович', N'uth4iz@mail.com', N'665fa3bb899731521622f3583242e122', N'8898318fa508496849aaeccc46cfef0ab697bce0fa40da533ed315ddcb40cd94'),
        (3, 1, N'Одинцов Серафим Артёмович', N'yzls62@outlook.com', N'3022a90f91cea0785a422cc39d8813a1', N'6d9852e16f4a8a83d4aa5e080562199efcf0784e954139c6fe47fec90cea0db1'),
        (4, 2, N'Степанов Михаил Артёмович', N'1diph5e@tutanota.com', N'e8bf270c897c43cf3c6983f997f9c65d', N'ed88d222ef3f334a0d14ed98652ee22d3fb16a9210d218fee4ba1ab577bd370c'),
        (5, 2, N'Ворсин Петр Евгеньевич', N'tjde7c@yahoo.com', N'b9040f74c5c92762fb4828262286376a', N'17afc0ff380218d7a6d4a643f690f11c2dc3d89895e046d84938f9cb43c75f67'),
        (6, 2, N'Старикова Елена Павловна', N'wpmrc3do@tutanota.com', N'818574a2006700691badfcb6d1a49ccb', N'06dbc62b2a2c0f9e73f6f8e8fc8c4be8ce4c9e54e2256e2c37c5546022225500'),
        (7, 3, N'Михайлюк Анна Вячеславовна', N'5d4zbu@tutanota.com', N'1499d35c0835fce5b0344c4cb4aca6c7', N'c32dc67d927a7d2461917439e3abc6f70e841153122b6cf905c75e13fc31397c'),
        (8, 3, N'Ситдикова Елена Анатольевна', N'ptec8ym@yahoo.com', N'a16f1973e16f36aedb6e9f8a2fb33af3', N'9a1a3ebe091f1d42767693a83c75fae63867ab5e024b5d80537555f77cc6df60'),
        (9, 3, N'Ворсин Петр Евгеньевич', N'1qz4kw@mail.com', N'9d3e31c3f29ef573a7cd70dfd3693b16', N'463f1661086d87c8270238e50977a3b6018b550d69d6fb7cc2e24d7e5fe5b7a7'),
        (10, 3, N'Старикова Елена Павловна', N'4np6se@mail.com', N'193773ef9331d084313d73755aa736ee', N'27d5561a847a27957a92b0378bd9b0ba8fead64778404fa3e9a25d93e491d155');

    INSERT INTO dbo.[suppliers] ([id], [name]) VALUES
        (1, N'Kari'),
        (2, N'Обувь для вас');

    INSERT INTO dbo.[manufacturers] ([id], [name]) VALUES
        (1, N'Kari'),
        (2, N'Marco Tozzi'),
        (3, N'Рос'),
        (4, N'Rieker'),
        (5, N'Alessio Nesca'),
        (6, N'CROSBY');

    INSERT INTO dbo.[categories] ([id], [name]) VALUES
        (1, N'Женская обувь'),
        (2, N'Мужская обувь');

    INSERT INTO dbo.[units] ([id], [name]) VALUES
        (1, N'шт.');

    INSERT INTO dbo.[products] ([id], [article], [name], [category_id], [manufacturer_id], [supplier_id], [unit_id], [price_kopecks], [discount], [description], [photo_path], [size_min], [size_max]) VALUES
        (1, N'А112Т4', N'Ботинки', 1, 1, 1, 1, 499000, 3, N'Женские Ботинки демисезонные kari', N'assets/1.jpg', 36, 41),
        (2, N'F635R4', N'Ботинки', 1, 2, 2, 1, 324400, 2, N'Ботинки Marco Tozzi женские демисезонные, размер 39, цвет бежевый', N'assets/2.jpg', 36, 41),
        (3, N'H782T5', N'Туфли', 2, 1, 1, 1, 449900, 4, N'Туфли kari мужские классика MYZ21AW-450A, размер 43, цвет: черный', N'assets/3.jpg', 40, 45),
        (4, N'G783F5', N'Ботинки', 2, 3, 1, 1, 590000, 2, N'Мужские ботинки Рос-Обувь кожаные с натуральным мехом', N'assets/4.jpg', 40, 45),
        (5, N'J384T6', N'Ботинки', 2, 4, 2, 1, 380000, 2, N'B3430/14 Полуботинки мужские Rieker', N'assets/5.jpg', 40, 45),
        (6, N'D572U8', N'Кроссовки', 2, 3, 2, 1, 410000, 3, N'129615-4 Кроссовки мужские', N'assets/6.jpg', 40, 45),
        (7, N'F572H7', N'Туфли', 1, 2, 1, 1, 270000, 2, N'Туфли Marco Tozzi женские летние, размер 39, цвет черный', N'assets/7.jpg', 36, 41),
        (8, N'D329H3', N'Полуботинки', 1, 5, 2, 1, 189000, 4, N'Полуботинки Alessio Nesca женские 3-30797-47, размер 37, цвет: бордовый', N'assets/8.jpg', 36, 41),
        (9, N'B320R5', N'Туфли', 1, 4, 1, 1, 430000, 2, N'Туфли Rieker женские демисезонные, размер 41, цвет коричневый', N'assets/9.jpg', 36, 41),
        (10, N'G432E4', N'Туфли', 1, 1, 1, 1, 280000, 3, N'Туфли kari женские TR-YR-413017, размер 37, цвет: черный', N'assets/10.jpg', 36, 41),
        (11, N'S213E3', N'Полуботинки', 2, 6, 2, 1, 215600, 3, N'407700/01-01 Полуботинки мужские CROSBY', NULL, 40, 45),
        (12, N'E482R4', N'Полуботинки', 1, 1, 1, 1, 180000, 2, N'Полуботинки kari женские MYZ20S-149, размер 41, цвет: черный', NULL, 36, 41),
        (13, N'S634B5', N'Кеды', 2, 6, 2, 1, 550000, 3, N'Кеды Caprice мужские демисезонные, размер 42, цвет черный', NULL, 40, 45),
        (14, N'K345R4', N'Полуботинки', 2, 6, 2, 1, 210000, 2, N'407700/01-02 Полуботинки мужские CROSBY', NULL, 40, 45),
        (15, N'O754F4', N'Туфли', 1, 4, 2, 1, 540000, 4, N'Туфли женские демисезонные Rieker артикул 55073-68/37', NULL, 36, 41),
        (16, N'G531F4', N'Ботинки', 1, 1, 1, 1, 660000, 12, N'Ботинки женские зимние ROMER арт. 893167-01 Черный', NULL, 36, 41),
        (17, N'J542F5', N'Тапочки', 2, 1, 1, 1, 50000, 13, N'Тапочки мужские Арт.70701-55-67син р.41', NULL, 40, 45),
        (18, N'B431R5', N'Ботинки', 2, 4, 2, 1, 270000, 2, N'Мужские кожаные ботинки/мужские ботинки', NULL, 40, 45),
        (19, N'P764G4', N'Туфли', 1, 6, 1, 1, 680000, 15, N'Туфли женские, ARGO, размер 38', NULL, 36, 41),
        (20, N'C436G5', N'Ботинки', 1, 5, 1, 1, 1020000, 15, N'Ботинки женские, ARGO, размер 40', NULL, 36, 41),
        (21, N'F427R5', N'Ботинки', 1, 4, 2, 1, 1180000, 15, N'Ботинки на молнии с декоративной пряжкой FRAU', NULL, 36, 41),
        (22, N'N457T5', N'Полуботинки', 1, 6, 1, 1, 460000, 3, N'Полуботинки Ботинки черные зимние, мех', NULL, 36, 41),
        (23, N'D364R4', N'Туфли', 1, 1, 1, 1, 1240000, 16, N'Туфли Luiza Belly женские Kate-lazo черные из натуральной замши', NULL, 36, 41),
        (24, N'S326R5', N'Тапочки', 2, 6, 2, 1, 990000, 17, N'Мужские кожаные тапочки "Профиль С.Дали"', NULL, 40, 45),
        (25, N'L754R4', N'Полуботинки', 1, 1, 1, 1, 170000, 2, N'Полуботинки kari женские WB2020SS-26, размер 38, цвет: черный', NULL, 36, 41),
        (26, N'M542T5', N'Кроссовки', 2, 4, 2, 1, 280000, 18, N'Кроссовки мужские TOFA', NULL, 40, 45),
        (27, N'D268G5', N'Туфли', 1, 4, 2, 1, 439900, 3, N'Туфли Rieker женские демисезонные, размер 36, цвет коричневый', NULL, 36, 41),
        (28, N'T324F5', N'Сапоги', 1, 6, 1, 1, 469900, 2, N'Сапоги замша Цвет: синий', NULL, 36, 41),
        (29, N'K358H6', N'Тапочки', 2, 4, 1, 1, 59900, 20, N'Тапочки мужские син р.41', NULL, 40, 45),
        (30, N'H535R5', N'Ботинки', 1, 4, 2, 1, 230000, 2, N'Женские Ботинки демисезонные', NULL, 36, 41);

    INSERT INTO dbo.[product_stock] ([product_id], [shoe_size], [quantity]) VALUES
        (1, 37, 2),
        (1, 38, 4),
        (2, 38, 5),
        (2, 39, 8),
        (3, 42, 2),
        (3, 43, 3),
        (4, 41, 3),
        (4, 42, 5),
        (5, 42, 6),
        (5, 43, 10),
        (6, 41, 2),
        (6, 44, 4),
        (7, 38, 6),
        (7, 39, 8),
        (8, 37, 4),
        (9, 40, 2),
        (9, 41, 4),
        (10, 37, 10),
        (10, 38, 5),
        (11, 41, 3),
        (11, 42, 3),
        (12, 40, 6),
        (12, 41, 8),
        (13, 42, 0),
        (14, 43, 3),
        (15, 37, 9),
        (15, 38, 9),
        (16, 38, 4),
        (16, 39, 5),
        (17, 41, 0),
        (18, 42, 5),
        (19, 38, 10),
        (19, 39, 5),
        (20, 39, 4),
        (20, 40, 5),
        (21, 37, 5),
        (21, 38, 6),
        (22, 38, 6),
        (22, 39, 7),
        (23, 37, 5),
        (24, 42, 7),
        (24, 43, 8),
        (25, 38, 7),
        (26, 42, 3),
        (27, 36, 6),
        (27, 37, 6),
        (28, 38, 5),
        (29, 41, 2),
        (30, 37, 3),
        (30, 38, 4);

    INSERT INTO dbo.[pickup_points] ([id], [address]) VALUES
        (1, N'420151, г. Лесной, ул. Вишневая, 32'),
        (2, N'125061, г. Лесной, ул. Подгорная, 8'),
        (3, N'630370, г. Лесной, ул. Шоссейная, 24'),
        (4, N'400562, г. Лесной, ул. Зеленая, 32'),
        (5, N'614510, г. Лесной, ул. Маяковского, 47'),
        (6, N'410542, г. Лесной, ул. Светлая, 46'),
        (7, N'620839, г. Лесной, ул. Цветочная, 8'),
        (8, N'443890, г. Лесной, ул. Коммунистическая, 1'),
        (9, N'603379, г. Лесной, ул. Спортивная, 46'),
        (10, N'603721, г. Лесной, ул. Гоголя, 41'),
        (11, N'410172, г. Лесной, ул. Северная, 13'),
        (12, N'614611, г. Лесной, ул. Молодежная, 50'),
        (13, N'454311, г.Лесной, ул. Новая, 19'),
        (14, N'660007, г.Лесной, ул. Октябрьская, 19'),
        (15, N'603036, г. Лесной, ул. Садовая, 4'),
        (16, N'394060, г.Лесной, ул. Фрунзе, 43'),
        (17, N'410661, г. Лесной, ул. Школьная, 50'),
        (18, N'625590, г. Лесной, ул. Коммунистическая, 20'),
        (19, N'625683, г. Лесной, ул. 8 Марта'),
        (20, N'450983, г.Лесной, ул. Комсомольская, 26'),
        (21, N'394782, г. Лесной, ул. Чехова, 3'),
        (22, N'603002, г. Лесной, ул. Дзержинского, 28'),
        (23, N'450558, г. Лесной, ул. Набережная, 30'),
        (24, N'344288, г. Лесной, ул. Чехова, 1'),
        (25, N'614164, г.Лесной,  ул. Степная, 30'),
        (26, N'394242, г. Лесной, ул. Коммунистическая, 43'),
        (27, N'660540, г. Лесной, ул. Солнечная, 25'),
        (28, N'125837, г. Лесной, ул. Шоссейная, 40'),
        (29, N'125703, г. Лесной, ул. Партизанская, 49'),
        (30, N'625283, г. Лесной, ул. Победы, 46'),
        (31, N'614753, г. Лесной, ул. Полевая, 35'),
        (32, N'426030, г. Лесной, ул. Маяковского, 44'),
        (33, N'450375, г. Лесной ул. Клубная, 44'),
        (34, N'625560, г. Лесной, ул. Некрасова, 12'),
        (35, N'630201, г. Лесной, ул. Комсомольская, 17'),
        (36, N'190949, г. Лесной, ул. Мичурина, 26');

    INSERT INTO dbo.[order_statuses] ([id], [name]) VALUES
        (1, N'Завершен'),
        (2, N'Новый');

    INSERT INTO dbo.[orders] ([id], [ordered_on], [delivery_on], [pickup_point_id], [customer_id], [pickup_code], [status_id]) VALUES
        (1, N'2025-02-27', N'2025-04-20', 1, 4, N'901', 1),
        (2, N'2022-09-28', N'2025-04-21', 11, 1, N'902', 1),
        (3, N'2025-03-21', N'2025-04-22', 2, 2, N'903', 1),
        (4, N'2025-02-20', N'2025-04-23', 11, 3, N'904', 1),
        (5, N'2025-03-17', N'2025-04-24', 2, 4, N'905', 1),
        (6, N'2025-03-01', N'2025-04-25', 15, 1, N'906', 1),
        (7, NULL, N'2025-04-26', 3, 2, N'907', 1),
        (8, N'2025-03-31', N'2025-04-27', 19, 3, N'908', 2),
        (9, N'2025-04-02', N'2025-04-28', 5, 4, N'909', 2),
        (10, N'2025-04-03', N'2025-04-29', 19, 4, N'910', 2);

    INSERT INTO dbo.[order_items] ([order_id], [product_id], [quantity]) VALUES
        (1, 1, 2),
        (1, 2, 2),
        (2, 3, 1),
        (2, 4, 1),
        (3, 5, 10),
        (3, 6, 10),
        (4, 7, 5),
        (4, 8, 4),
        (5, 1, 2),
        (5, 2, 2),
        (6, 3, 1),
        (6, 4, 1),
        (7, 5, 10),
        (7, 6, 10),
        (8, 7, 5),
        (8, 8, 4),
        (9, 9, 5),
        (9, 10, 1),
        (10, 11, 5),
        (10, 12, 5);

    IF (SELECT COUNT_BIG(*) FROM dbo.[roles]) <> 3
        THROW 51002, N'Не совпало число записей roles.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[users]) <> 10
        THROW 51002, N'Не совпало число записей users.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[suppliers]) <> 2
        THROW 51002, N'Не совпало число записей suppliers.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[manufacturers]) <> 6
        THROW 51002, N'Не совпало число записей manufacturers.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[categories]) <> 2
        THROW 51002, N'Не совпало число записей categories.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[units]) <> 1
        THROW 51002, N'Не совпало число записей units.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[products]) <> 30
        THROW 51002, N'Не совпало число записей products.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[product_stock]) <> 50
        THROW 51002, N'Не совпало число записей product_stock.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[pickup_points]) <> 36
        THROW 51002, N'Не совпало число записей pickup_points.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[order_statuses]) <> 2
        THROW 51002, N'Не совпало число записей order_statuses.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[orders]) <> 10
        THROW 51002, N'Не совпало число записей orders.', 1;

    IF (SELECT COUNT_BIG(*) FROM dbo.[order_items]) <> 20
        THROW 51002, N'Не совпало число записей order_items.', 1;

    IF (SELECT COALESCE(SUM(stock), 0) FROM dbo.catalog) <> 252
        THROW 51003, N'Не совпал суммарный остаток товаров.', 1;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
SELECT DB_NAME() AS database_name,
    (SELECT COUNT(*) FROM dbo.products) AS products,
    (SELECT COUNT(*) FROM dbo.product_stock) AS stock_by_size,
    (SELECT COUNT(*) FROM dbo.users) AS users,
    (SELECT COUNT(*) FROM dbo.pickup_points) AS pickup_points,
    (SELECT COUNT(*) FROM dbo.orders) AS orders,
    (SELECT COUNT(*) FROM dbo.order_items) AS order_items;
GO
