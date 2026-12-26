# Phase 1: Foundation and the naive baseline

**Goal:** build the data model and a deliberately naive checkout, then prove with a load test that it breaks under concurrency. This gives the "before" numbers for every later fix.

## 1. Business problem

A merchant platform hosts many stores (tenants). Each store runs flash sales: a small, fixed stock of a discounted item goes live at a set time, and thousands of customers hit checkout within seconds.

| Failure | Business impact |
|---|---|
| Overselling (more orders than stock) | Cancellations, refunds, lost trust |
| Duplicate orders or charges on client retries | Chargebacks, support load |
| Traffic spikes and abusive clients | Downtime for every tenant |
| Cross-tenant data leaks | Security incident |
| Slow checkout at peak demand | Abandoned carts |

The same problems appear in fintech (balances, order books): correctness under concurrency, exactly-once effects, fairness under load.

### Scope

- **In v1:** tenants, products, flash sales, inventory, checkout, idempotency, rate limiting, tenant isolation, load and integration tests.
- **Out:** real payments (orders carry a status instead), user accounts (API key per tenant plus a client id header), frontend, message queues and microservices.

## 2. Environment

| Item | Choice |
|---|---|
| OS | Windows, PowerShell |
| Runtime | .NET 10 (`net10.0`), ASP.NET Core with controllers |
| Data | PostgreSQL 16 and Redis 7 via Docker Compose |
| ORM | EF Core 10.x with Npgsql, `EFCore.NamingConventions` (snake_case) |
| Load testing | k6 |

### Solution layout

```
FlashSale/
├── docker-compose.yml
├── FlashSale.slnx
├── loadtests/checkout.js
├── src/
│   ├── FlashSale.Domain/          # entities, no framework dependencies
│   ├── FlashSale.Infrastructure/  # EF Core, DbContext, migrations, seeder
│   └── FlashSale.Api/             # controllers, wiring
└── tests/FlashSale.Tests/
```

## 3. Data model and design decisions

Entities: `Tenant`, `Product`, `FlashSaleEvent`, `SaleInventory`, `Order`.

1. **Stock lives in its own table (`sale_inventory`).** Every checkout writes to this row, so keeping it narrow isolates the contention hot spot.
2. **Every tenant-owned table carries `tenant_id`**, ready for global query filters in the multi-tenancy phase.
3. **Money is `decimal`**, stored as `numeric(18,2)`.
4. **Time-ordered GUIDs** (`Guid.CreateVersion7()`) keep primary-key inserts index-friendly.
5. **`Order.Status` is an enum stored as a string**; `Order.Total` is computed, not stored, so it cannot drift.
6. **Database safety net:** `CHECK (available >= 0)` on `sale_inventory`.
7. **`Version` maps to Postgres `xmin`** (`IsRowVersion()`), reserved for the optimistic concurrency strategy in Phase 2. It is not a real column.
8. **Naming:** snake_case everywhere, so raw SQL in later phases needs no quoted identifiers.

## 4. The naive checkout (on purpose)

`POST /sales/{saleId}/checkout/naive`:

1. Read `available` from `sale_inventory`
2. Check `available >= quantity`
3. Write back `available - quantity`, computed from the value read in step 1
4. Insert the order

The read, check and write are separate steps with no atomicity, which is a classic **lost update**.

## 5. Load test

`loadtests/checkout.js` (k6): 200 virtual users, 1000 checkout attempts, against a sale with **100 units**.

```powershell
docker compose exec postgres psql -U flashsale -d flashsale -c "update sale_inventory set available = 100; delete from orders;"
k6 run loadtests/checkout.js
```

### Results (naive)

| Metric | Value |
|---|---|
| Stock | 100 |
| Orders created | **1000** |
| Oversold | **900** (10x) |
| Final `available` | **91** |
| `sold_out` responses (409) | 0 |
| p95 latency | 2.89 s |
| Throughput | ~134 req/s |

**Why:** all concurrent requests read the same stale `available`, passed the check, and wrote back nearly the same value. 1000 orders reduced the counter by only 9. The `CHECK (available >= 0)` constraint never fired, because the bug leaves the counter too high rather than negative. A database constraint is a safety net, not a replacement for correct concurrency logic.

## 6. Problems hit and how they were solved

| Problem | Cause | Fix |
|---|---|---|
| `NU1202`: EF Core 11.0.1 incompatible with `net10.0` | `dotnet add package` pulled the newest major version | Pin EF packages with `--version "10.*"` |
| `password authentication failed for user "flashsale"` | A local Windows PostgreSQL service already owned port 5432 | Map the container to host port **5433** and update the connection string |
| `Unable to resolve DbContextOptions` during `dotnet ef` | `AddDbContext` missing or after `builder.Build()` | Register the DbContext before building the host |
| Build error after deleting `WeatherForecast` | Template controller still referenced the model | Delete the controller as well |
| Mixed PascalCase and snake_case tables | Default EF naming vs. explicit table names | Add `UseSnakeCaseNamingConvention()`; reset the dev database and recreate the migration |
| `CS0122: DevSeeder is inaccessible` | Visual Studio generated an `internal` class | Declare it `public static class` |
| `address already in use` on port 5270 | An earlier instance of the API was still running | Stop it, then run only the Release build for load tests |
| `sorry, too many clients already` from `psql` | The API connection pool consumed Postgres's connection slots during the stampede | Stop the API to release connections; cap the pool with `Maximum Pool Size=50` |

## 7. Takeaways

- Without atomicity, reading then writing stock loses updates, and concurrency bugs appear as silent over-acceptance, not errors.
- The failure only shows under realistic parallel load, so load testing is part of correctness, not an extra.
- Connection pool size and `max_connections` are real concurrency limits that interact with load.

## 8. Next: Phase 2, fixing correctness

Compare three strategies against the same test and record orders created, oversell, p95 latency and throughput:

1. Atomic conditional `UPDATE ... WHERE available >= @qty`
2. Pessimistic locking (`SELECT ... FOR UPDATE`)
3. Optimistic concurrency (`xmin` with retry)

Target: exactly 100 orders, 0 oversold, `available = 0`.
