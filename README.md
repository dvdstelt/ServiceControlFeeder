# ServiceControl Feeder

A traffic generator for [ServiceControl](https://docs.particular.net/servicecontrol/). It runs real
NServiceBus endpoints that continuously produce **audit**, **error** and **monitoring** data so a
ServiceControl + ServicePulse setup has something to show, and it can **flood** the audit or error
ingestion for stress tests.

Because it uses real endpoints, the data is genuine: ServicePulse sees real processed messages, real
failures, and real processing/critical-time metrics. Switching transports is a configuration change.

## What it does

- Runs several simulated endpoints (Sales, Billing, Shipping, Reporting by default), each:
  - auditing processed messages to the ServiceControl **audit** queue,
  - forwarding failures to the **error** queue,
  - reporting metrics to the **monitoring** instance (processing time, critical time, throughput, retries).
- Drives a real **order flow** across endpoints: SubmitOrder starts an **OrderSaga** on Sales, which
  sends ProcessPayment to Billing, ShipOrder to Shipping and SendInvoice to Billing. All hops of one
  order share a ConversationId, so the **flow diagram** in ServicePulse shows the whole conversation.
- The saga reports its state changes to ServiceControl via the **saga audit plugin**
  (`NServiceBus.SagaAudit`), visible per message in ServicePulse / ServiceInsight. Saga storage is
  in-memory (NonDurable), so state is lost on restart by design.
- Failures throw one of **five distinct exception types** (payment declined, inventory shortage,
  invalid order, downstream timeout, database deadlock), so ServicePulse builds multiple
  failed-message **groups**, each accumulating messages that can be retried as a group.
- A web dashboard (default http://localhost:8080) to, per endpoint, live-adjust:
  - message rate (messages/sec),
  - processing time (drives the *Processing Time* metric),
  - critical time (drives the *Critical Time* metric, via delayed delivery),
  - error rate (%),
  - enable/disable, plus a master Start/Stop for the whole feed.
  Rate and failure decisions are made at processing time, so changes apply immediately, including to
  follow-up messages of in-flight conversations.
- A separate **Monitoring on/off** toggle in the header. Metrics reporting runs on its own timer
  regardless of the feed, so even when the feed is stopped the endpoints keep sending metric data to
  ServiceControl. Turn this off to silence that traffic entirely (it restarts the endpoints, since
  metrics is a startup-time feature). It is independent of the Start/Stop feed button.
- A **flood** mode (from the dashboard or the command line) that blasts one endpoint with a burst of
  audit or error messages, optionally writing them **straight to the audit/error queue** so a run of
  100.000 messages does not have to travel through the endpoints first.

## Requirements

- .NET 10 SDK (a `global.json` pins it).
- A running ServiceControl error, audit and monitoring instance, plus the transport broker.
- An NServiceBus license for runs beyond the trial window (see below).

## Configure

All settings live in [`src/ServiceControlFeeder/appsettings.json`](src/ServiceControlFeeder/appsettings.json)
under the `Feeder` section. Any value can be overridden with environment variables using the
`Feeder__Section__Key` convention (double underscores).

### Transport

`Feeder:Transport` selects one of: `RabbitMQ` (default), `SqlServer`, `AzureServiceBus`, `AmazonSQS`,
`AzureStorageQueues`, `IBMMQ`, `LearningTransport`. Each has its own connection block; only the
selected one needs to be filled in.

`LearningTransport` needs no broker at all — messages are exchanged through files on disk, useful for
trying the feeder (or a file-based ServiceControl setup) without infrastructure:

```json
"Learning": {
  "StorageDirectory": "C:\\temp\\feeder-messages"
}
```

Leave `StorageDirectory` empty to default to `.learningtransport` under the working directory. Note
that ServiceControl must point at the same folder to ingest what the feeder produces.

For IBM MQ:

```json
"IbmMq": {
  "Host": "localhost",
  "Port": 1414,
  "QueueManagerName": "QM1",
  "Channel": "DEV.APP.SVRCONN",
  "User": "app",
  "Password": "PASSWORD"
}
```

### Credentials and local overrides

`appsettings.json` is committed and contains placeholders only — do not put real passwords in it.
Real connection settings belong in one of these (strongest last):

1. `appsettings.local.json` next to `appsettings.json` — same shape, only the keys you want to
   override. This file is **gitignored**.
2. .NET user secrets: `dotnet user-secrets set "Feeder:RabbitMq:ConnectionString" "host=..."`
3. Environment variables: `Feeder__RabbitMq__ConnectionString=host=...`

Example `appsettings.local.json`:

```json
{
  "Feeder": {
    "RabbitMq": {
      "ConnectionString": "host=192.168.1.20;port=5672;username=USER;password=PASS;virtualHost=/",
      "ManagementApiUrl": "http://192.168.1.20:15672",
      "ManagementApiUserName": "USER",
      "ManagementApiPassword": "PASS"
    }
  }
}
```

### RabbitMQ (primary)

```json
"RabbitMq": {
  "ConnectionString": "host=192.168.1.20;port=5672;username=USERNAME;password=PASSWORD;virtualHost=/",
  "RoutingTopology": "Conventional",
  "QueueType": "Quorum",
  "ManagementApiUrl": "http://192.168.1.20:15672",
  "ManagementApiUserName": "USERNAME",
  "ManagementApiPassword": "PASSWORD"
}
```

> **Management API:** the RabbitMQ transport (v11+) verifies the broker through the management API
> (port 15672). The URL it would otherwise infer from the connection string reuses the AMQP port and
> fails, so set `ManagementApiUrl` explicitly. Match `QueueType` to how ServiceControl created its
> `audit`/`error` queues (`Quorum` on recent installs, `Classic` on older ones).

### ServiceControl queue names

Defaults match a standard install:

```json
"Queues": {
  "Audit": "audit",
  "Error": "error",
  "Monitoring": "Particular.Monitoring"
}
```

Saga state updates go to the `Audit` queue (the audit instance ingests them) — modern ServiceControl
warns if they arrive in its main queue instead.

### License

```json
"License": { "Path": "", "EnvVar": "NSB_LICENSE" }
```

Provide a license file path, or leave `Path` blank and set the `NSB_LICENSE` environment variable to the
license XML. Without either, NServiceBus runs in trial mode.

### Endpoints

The `Endpoints` array defines the starting knobs for each simulated endpoint. They can all be changed
live from the dashboard:

```json
{ "Name": "Sales", "Role": "Sales", "MessagesPerSecond": 2, "ProcessingTimeMs": 60, "ProcessingJitterMs": 40, "CriticalTimeMs": 0, "ErrorRatePercent": 2 }
```

`Role` determines the endpoint's part in the order flow:

| Role        | Behaviour                                                                  |
|-------------|----------------------------------------------------------------------------|
| `Sales`     | Runs the OrderSaga; receives SubmitOrder, orchestrates the whole flow      |
| `Billing`   | Handles ProcessPayment (replies to the saga) and SendInvoice               |
| `Shipping`  | Handles ShipOrder (replies to the saga)                                    |
| `Reporting` | Handles GenerateReport                                                     |
| `Generic`   | Handles every command, no follow-up sends                                  |

When `Role` is omitted it is inferred from the name, falling back to `Generic`. The Sales rate is
effectively the *orders per second*: each order fans out into ~6 audited messages across the flow.

### Multiple instances per endpoint

`Instances` (default 1, also adjustable live from the dashboard) starts that many competing consumers
on the same queue, each reporting metrics under its own instance id (`Feeder.Billing-1`,
`Feeder.Billing-2`, ...). ServicePulse monitoring then shows the endpoint with multiple instances and a
per-instance breakdown. Throughput does not increase: the configured rate is simply shared across the
instances. Sales is fixed at one instance because the order saga uses in-memory persistence; competing
consumers would lose saga state.

## Run

### Web dashboard (default)

```bash
cd src/ServiceControlFeeder
dotnet run
```

Open http://localhost:8080. The feed starts **paused**; a banner on the dashboard reminds you until you
press **Start feed**. Change the port with `Web:Port` (or the `PORT` environment variable). The server
binds to `0.0.0.0`, so it is reachable from other machines on the network.

### Flood mode (command line)

```bash
# Flood the audit ingestion with 100k messages as fast as possible
dotnet run -- --flood audit --count 100000

# Flood the error ingestion at 500 messages/second
dotnet run -- --flood error --count 50000 --rate 500

# Raise processing concurrency for higher drain throughput
dotnet run -- --flood error --count 100000 --concurrency 32

# Skip the endpoints entirely: write the 100k messages straight to the audit queue
dotnet run -- --flood audit --count 100000 --direct
```

| Flag            | Meaning                                              | Default |
|-----------------|------------------------------------------------------|---------|
| `--flood <k>`   | `audit` or `error`                                   | audit   |
| `--count <n>`   | number of messages                                   | 100000  |
| `--rate <n>`    | messages/second, `0` = unbounded                     | 0       |
| `--concurrency` | processing concurrency for the flood endpoint        | config  |
| `--direct`      | write straight to the audit/error queue (see below)  | off     |

Flood mode stands up a single dedicated endpoint, sends the burst, waits for it to drain into
ServiceControl's audit/error queue, prints a summary, and exits. The dashboard also has a flood panel
that runs on top of the continuous feed.

### Direct to queue

A normal flood costs a send, a receive, a handler invocation and an audit send per message, all bounded
by endpoint concurrency, so a run of 100.000 messages takes a while. **Direct** mode (the `--direct`
flag, or the *Direct to queue* checkbox in the dashboard's flood panel) skips the endpoints: it
assembles each message with the headers ServiceControl expects from a real endpoint (processing
endpoint and machine, processing started/ended, time sent, conversation id, and for errors the failed
queue, time of failure and exception info) and writes it straight to the audit or error queue in
batches, through the raw transport dispatcher. One queue write per message, so the only limit is how
fast the broker accepts them.

The messages are indistinguishable from endpoint-produced ones as far as ServiceControl is concerned:
they show up as processed or failed messages for the selected endpoint, with a real body and a real
processing time, and a failed message retried from ServicePulse goes to that endpoint's actual queue.

What direct mode does *not* do, by design:

- nothing is really processed, so no endpoint activity and no **monitoring** data is produced,
- the processing time is written into the headers rather than actually spent,
- the dashboard counts them as sent, never as processed.

Use direct mode to fill ServiceControl with data quickly; use the normal flood when the endpoints
themselves, or the monitoring instance, are part of what you want to exercise.

## How the metrics are driven

- **Processing time** — the handler delays for the configured time (plus jitter) before completing.
- **Critical time** — messages are delivered with a configured delay, widening the gap between *sent*
  and *processed*, which is what ServiceControl reports as critical time.
- **Errors** — each handler rolls the endpoint's error-rate dice at processing time and throws one of
  five exception types; recoverability is set to zero retries so failures reach the error queue
  immediately. Retrying a failed message from ServicePulse re-rolls the dice, so most retries succeed.
  Note that retried saga messages may hit a saga instance that no longer exists (in-memory storage);
  those are discarded by the saga-not-found behaviour.

## Switching transports

1. Set `Feeder:Transport` to the desired transport.
2. Fill in that transport's connection block.
3. Restart. The transport is selected at startup; the dashboard shows which one is active.

All transport packages are referenced, so no rebuild with different packages is required.

## License

[MIT](LICENSE)

## Project layout

```
src/ServiceControlFeeder/
  Program.cs                 Entry point: web host or flood mode
  Configuration/             appsettings binding
  Transports/                Transport selection + factory
  Messages/                  Message contracts + override headers
  Endpoints/                 Endpoint builder, roles, OrderSaga, role handlers
  Simulation/                Live settings, simulated work, exception types, stats
  Hosting/                   Endpoint lifetime, load generator, flood coordinator
  Flood/                     Headless flood runner + options
  Web/                       Minimal API, SignalR hub, snapshot broadcaster
  wwwroot/                   Dashboard (HTML/CSS/JS)
```
