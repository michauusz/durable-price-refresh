# durable-price-refresh

[![CI](https://github.com/michauusz/durable-price-refresh/actions/workflows/ci.yml/badge.svg)](https://github.com/michauusz/durable-price-refresh/actions/workflows/ci.yml)

A long-running price refresh behind a fast HTTP API, built with Azure Durable Functions (.NET 10, isolated worker) and the Async Request-Reply pattern.

It runs locally with Docker and the Azure Functions Core Tools. No Azure account is needed.

## The problem

A shop refreshes its product prices from a supplier API. The API is slow, limits how many calls you can make, and sometimes answers with 429 or 503. Refreshing a whole catalog can take minutes.

Doing that inside one HTTP request does not work well:

- the client, a proxy or a load balancer times out before the work is done;
- the user waits with no idea of the progress;
- if the process restarts halfway, all progress is lost;
- a client that retries after a timeout starts the same work twice.

## The solution

The API accepts the request, returns `202 Accepted` with a link to a status endpoint, and does the work in the background. The client polls the status until the refresh is finished.

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant Api as HTTP functions
    participant Orch as Orchestrator
    participant Act as Activities
    participant Supplier as Supplier API (simulated)
    participant Tables as Table Storage

    Client->>Api: POST /api/price-refresh
    Api->>Orch: start (instance id from requestId)
    Api-->>Client: 202 Accepted, Location, Retry-After

    Orch->>Act: GetProducts
    Act-->>Orch: products

    par at most 4 batches at a time (fan-out)
        Orch->>Act: RefreshPriceBatch
        Act->>Supplier: get prices for the batch
        Supplier-->>Act: prices, or 429 / 503
        Act->>Tables: upsert prices
        Act-->>Orch: batch result (retried on transient errors)
    end
    Note over Orch: custom status after every batch

    loop until finished
        Client->>Api: GET /api/price-refresh/{id}
        Api-->>Client: 200 Running, progress 80 of 300
    end

    Orch->>Act: SaveSummary (fan-in)
    Act->>Tables: upsert summary
    Client->>Api: GET /api/price-refresh/{id}
    Api-->>Client: 200 Completed, result
```

The product catalog and the supplier are simulated, so the project has no external dependencies. The supplier waits 1 to 3 seconds per call and fails about 10% of the time. With the default settings, 300 products in 15 batches take about 10 seconds.

## API

| Request | Response |
|---|---|
| `POST /api/price-refresh` | `202` with `Location` and `Retry-After` for a new refresh |
| the same `requestId` again | the existing refresh: `202` while it runs, `200` once it finished |
| the same `requestId`, other categories | `409` |
| invalid JSON, category or `requestId` | `400` |
| `GET /api/price-refresh/{id}` | `200` with status, progress and result; `404` if unknown |
| `POST /api/price-refresh/{id}/cancel` | `202`; `409` if already finished; `404` if unknown |

The body of the first request is optional. `categories` is a list, or a single name, of `books`, `electronics`, `garden`, `kitchen`, `sports` and `toys`. Use `all`, or leave it out, for the whole catalog. `requestId` is an optional idempotency key.

The status is one of `Pending`, `Running`, `Completed`, `Failed`, `Canceled` or `Suspended`.

## Run it locally

You need:

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local)
- [Docker](https://docs.docker.com/get-docker/)

```bash
git clone https://github.com/michauusz/durable-price-refresh.git
cd durable-price-refresh

docker compose up -d        # Azurite, the Azure Storage emulator

cd src/PriceRefresh.Functions
cp local.settings.json.example local.settings.json
dotnet run                  # builds the app and starts the Functions host
```

The API listens on `http://localhost:7071`. `func start` works too, but the Core Tools recommend `dotnet run` for isolated worker projects. The first start logs a few 404 and 409 messages from storage while Durable Functions creates its tables and queues. That is expected.

The examples below use bash. On Windows, Git Bash works.

**Start a refresh**

```bash
curl -i -X POST http://localhost:7071/api/price-refresh \
  -H "Content-Type: application/json" \
  -d '{"categories":["all"],"requestId":"demo-1"}'
```

```
HTTP/1.1 202 Accepted
Location: http://localhost:7071/api/price-refresh/price-refresh-demo-1
Retry-After: 5

{"id":"price-refresh-demo-1","status":"Pending","links":{"self":"http://localhost:7071/api/price-refresh/price-refresh-demo-1","cancel":"http://localhost:7071/api/price-refresh/price-refresh-demo-1/cancel"}}
```

**Ask for the status a few times**

```bash
curl http://localhost:7071/api/price-refresh/price-refresh-demo-1
```

While it runs (shortened):

```json
{ "status": "Running", "progress": { "total": 300, "processed": 80, "failed": 0 }, "result": null }
```

When it is done (shortened):

```json
{
  "status": "Completed",
  "progress": { "total": 300, "processed": 300, "failed": 0 },
  "result": {
    "totalProducts": 300, "updated": 185, "unchanged": 115, "failed": 0,
    "batches": 15, "failedBatches": 0
  }
}
```

**Cancel a refresh**

```bash
curl -X POST http://localhost:7071/api/price-refresh \
  -H "Content-Type: application/json" -d '{"requestId":"demo-2"}'
sleep 4     # let a few batches finish

curl -X POST http://localhost:7071/api/price-refresh/price-refresh-demo-2/cancel
sleep 2     # cancelling takes about a second

curl http://localhost:7071/api/price-refresh/price-refresh-demo-2
```

The last response (shortened):

```json
{ "status": "Canceled", "progress": { "total": 300, "processed": 100, "failed": 0 }, "cancelReason": "Canceled by user request." }
```

To get more time to watch or cancel a run, raise the supplier delays in `local.settings.json`. To see retries and failed batches, raise `SupplierApi__FailureRate`, for example to `0.7`.

### Settings

| Key | Meaning | Default |
|---|---|---|
| `AzureWebJobsStorage` | Storage for the Functions runtime and Durable Functions state | Azurite |
| `PriceDataStorage` | Storage for prices and summaries | Azurite |
| `PriceRefresh__BatchSize` | Products per supplier call | `20` |
| `PriceRefresh__MaxParallelBatches` | Batches running at the same time, per refresh | `4` |
| `SupplierApi__MinDelayMilliseconds` / `MaxDelayMilliseconds` | Simulated response time | `1000` / `3000` |
| `SupplierApi__FailureRate` | Share of calls that fail with 429 or 503 | `0.1` |

## Key ideas

**Replay and determinism.** The orchestrator does not stay in memory while it waits. Every finished step is written to a history. When the next result arrives, Durable Functions runs the orchestrator again from the top and feeds it the recorded results until it reaches the first step that has not happened yet. This only works if the code makes the same decisions every time. So the orchestrator reads no clock, no random numbers and no configuration, and does no I/O. The time comes from the context, the batch settings come in with the input, and everything else happens in activities. The Durable analyzers turn common mistakes such as `DateTime.UtcNow` into build errors.

**Restarts.** Because the history is in storage, a refresh survives a crash. I killed the host after 4 of 15 batches and started it again: the refresh completed, and only the other 11 batches ran. It took about 5 minutes to continue, because Durable Functions hides a message it is working on for 5 minutes by default (`workItemQueueVisibilityTimeout`), and nobody released those messages after the crash.

**Fan-out/fan-in with a limit.** Running batches one by one is safe but slow. Running all of them at once would break the supplier's limit. The orchestrator keeps at most `MaxParallelBatches` running, and starts the next one as soon as any of them finishes (`Task.WhenAny`).

**Retry policy.** Transient errors (supplier 429 or 503, storage timeouts and outages) are tried up to 4 times, with waits of 2, 4 and 8 seconds. The waits are durable timers, so no thread is blocked. If a batch still fails, its products are counted as failed and the refresh goes on. Any other error, such as a bug or missing permissions, would hit every batch, so it fails the whole refresh and its message is shown in the status.

**Custom status.** After every batch the orchestrator publishes `{ total, processed, failed }`. The status endpoint reads it, so the client can show progress.

**Idempotent start.** The instance id is built from `requestId`. Sending the same request again returns the existing refresh and does not start a second one. A completed refresh is not restarted either.

**Idempotent activities.** Durable Functions runs an activity at least once, not exactly once. All writes are upserts keyed by SKU or instance id, so repeating one changes nothing.

**Own status endpoint.** Durable Functions can create the 202 response by itself (`CreateCheckStatusResponse`). Its links contain a system key that also allows terminating or deleting any instance. This project returns its own links and its own status format, so clients only see what they need.

## Why Durable Functions and not a queue and a worker?

Both work. For this case Durable Functions gives me progress, retries per step, fan-in and a queryable status without writing that code or designing the tables for it. With a queue I would have to store the state of each run, count finished batches safely, and detect the last one.

I would choose Service Bus with a worker when:

- the messages are independent and nobody needs one combined result;
- the volume is very high, because the history and replay add storage calls and latency to every step;
- other systems, or services not written with Durable Functions, need to consume the same messages;
- I need ordering (sessions), dead-letter queues or one global limit on parallel consumers;
- the team wants plain, long-running .NET code without the determinism rules.

## Project structure

```
src/PriceRefresh.Functions/
├── Api/             HTTP functions: start, status, cancel
├── Orchestration/   Orchestrator, batch planning, retry policy
│   └── Activities/  GetProducts, RefreshPriceBatch, SaveSummary
├── Supplier/        Simulated supplier API
├── Catalog/         Sample products (Bogus with a fixed seed)
├── Storage/         Table Storage access
└── Models/          Input, batch, progress and summary records
tests/PriceRefresh.Functions.Tests/
infra/main.bicep     Azure resources (optional)
```

## Tests

```bash
dotnet test
```

The unit tests use xUnit v3, AwesomeAssertions and NSubstitute. They need no Docker and no storage. They cover:

- batching, progress, retry rules and status mapping;
- the activities and the storage code, with substituted Azure clients;
- the orchestrator with a substituted `TaskOrchestrationContext`: the parallel limit, batches finishing in any order, failed batches and progress;
- the HTTP functions: idempotent start, conflicts, validation and cancellation.

There are no integration tests yet. The unit tests do not simulate replay, and the full flow with the Functions host and Azurite was checked by hand.

## Azure (optional)

`infra/main.bicep` describes a Flex Consumption Function App with a storage account and Application Insights. CI compiles the template, but I have not deployed it.

```bash
az deployment group create --resource-group <your-group> --template-file infra/main.bicep

cd src/PriceRefresh.Functions
func azure functionapp publish <function-app-name>
```

The first command creates the resources, which can cost money, and prints the app name as `functionAppName`. The second one uploads the code. In Azure the endpoints require a function key. Send it in the `x-functions-key` header, because the links in the responses do not contain it.

## Limits and possible improvements

1. **One limit for all refreshes.** The limit of 4 parallel batches applies to one refresh. Two refreshes at the same time make up to 8 supplier calls. A Durable Entity used as a semaphore, or a fixed instance id for the whole catalog, would fix that.
2. **Integration tests.** Run the Functions host against Azurite with Testcontainers, to cover replay, serialization and real storage behaviour.
3. **Cooperative cancellation.** Cancel uses Terminate: batches already running still save their prices, and no summary is written. An external event would let the orchestrator stop starting batches and save a partial summary.
4. **Real catalog data.** Current prices always come from the sample catalog, so every run compares against the same starting prices. A real version would read the catalog it updates.
5. **Production setup.** Managed identity instead of connection strings, OpenTelemetry tracing, a timer that purges old history, and the Durable Task Scheduler as the storage backend for higher load.

## License

[MIT](LICENSE)
