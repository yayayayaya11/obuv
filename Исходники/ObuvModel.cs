using System.Configuration;
using System.Data.Common;
using System.Data.Entity;
using System.Data.Entity.Core.EntityClient;
using System.Data.Entity.Core.Mapping;
using System.Data.Entity.Core.Metadata.Edm;
using System.Data.Entity.SqlServer;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Obuv;

internal static class ObuvModel
{
    private static readonly Lazy<MetadataWorkspace> Model = new(LoadMetadata);

    public static EntityConnection Connect()
    {
        string settings = ConfigurationManager.ConnectionStrings["Obuv"]?.ConnectionString
            ?? throw new ConfigurationErrorsException("В App.config отсутствует строка подключения Obuv.");
        MetadataWorkspace metadata = Model.Value;
        var sql = new SqlConnection(settings);
        try
        {
            return new EntityConnection(metadata, sql, entityConnectionOwnsStoreConnection: true);
        }
        catch
        {
            sql.Dispose();
            throw;
        }
    }

    private static MetadataWorkspace LoadMetadata()
    {
        const string provider = MicrosoftSqlProviderServices.ProviderInvariantName;
        DbProviderFactories.RegisterFactory(provider, SqlClientFactory.Instance);
        DbConfiguration.SetConfiguration(new MicrosoftSqlDbConfiguration());

        using Stream file = typeof(ObuvModel).Assembly.GetManifestResourceStream("Obuv.edmx")
            ?? throw new InvalidOperationException("Не удалось найти модель Obuv.edmx.");
        XNamespace edmx = "http://schemas.microsoft.com/ado/2009/11/edmx";
        XElement runtime = XDocument.Load(file).Root!.Element(edmx + "Runtime")!;
        XElement storage = runtime.Element(edmx + "StorageModels")!.Elements().Single();
        XElement conceptual = runtime.Element(edmx + "ConceptualModels")!.Elements().Single();
        XElement mapping = runtime.Element(edmx + "Mappings")!.Elements().Single();

        // Файл использует имя провайдера конструктора EDMX. В приложении модель работает с Microsoft.Data.SqlClient.
        storage.SetAttributeValue("Provider", provider);
        using var csdl = conceptual.CreateReader();
        using var ssdl = storage.CreateReader();
        using var msl = mapping.CreateReader();
        var entities = new EdmItemCollection([csdl]);
        var tables = new StoreItemCollection([ssdl]);
        var mappings = new StorageMappingItemCollection(entities, tables, [msl]);
        return new MetadataWorkspace(() => entities, () => tables, () => mappings);
    }
}
