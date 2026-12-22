using Azure.Data.Tables;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Orchestration;
using PriceRefresh.Functions.Storage;
using PriceRefresh.Functions.Supplier;

var builder = FunctionsApplication.CreateBuilder(args);

const int CatalogSize = 300;

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IProductCatalog>(_ => new FakeProductCatalog(CatalogSize));

builder.Services.AddOptions<PriceRefreshOptions>()
    .Bind(builder.Configuration.GetSection(PriceRefreshOptions.SectionName))
    .Validate(o => o.BatchSize >= 1 && o.MaxParallelBatches >= 1, "BatchSize and MaxParallelBatches must be at least 1.")
    .ValidateOnStart();

builder.Services.AddOptions<SupplierApiOptions>()
    .Bind(builder.Configuration.GetSection(SupplierApiOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SupplierApiOptions>, SupplierApiOptionsValidator>();
builder.Services.AddSingleton<ISupplierPriceApi, SimulatedSupplierPriceApi>();

// Application data (prices, summaries) uses its own connection setting, separate from the
// AzureWebJobsStorage account that the Functions runtime and Durable Functions use internally.
var priceDataConnection = builder.Configuration["PriceDataStorage"]
    ?? throw new InvalidOperationException("The PriceDataStorage setting is missing. See local.settings.json.example.");
builder.Services.AddSingleton(new TableServiceClient(priceDataConnection));
builder.Services.AddSingleton<TableStorageStore>();
builder.Services.AddSingleton<IPriceStore>(sp => sp.GetRequiredService<TableStorageStore>());
builder.Services.AddSingleton<ISummaryStore>(sp => sp.GetRequiredService<TableStorageStore>());

builder.Build().Run();
