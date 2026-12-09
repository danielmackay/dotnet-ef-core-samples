# Azure SQL Database container (Ignite 2026): research

Researched 2026-12-08. Status: **public preview**.

## Answer

Yes. At Microsoft Ignite 2026 (16–17 November 2026) Microsoft announced the public preview of the **Azure SQL Database container**, `mcr.microsoft.com/mssql/azure-sql-db-server:latest`. It runs the Azure SQL Database engine (not SQL Server), ships native `linux/amd64` and `linux/arm64` images, and is free for local development and test [1][2][3][5]. Tested locally on Apple Silicon, it runs EF Core 11's `SELECT TOP(n) WITH APPROXIMATE ... FROM VECTOR_SEARCH(...)` and builds v3 (writable) vector indexes. Full-text search also works there, even though the FAQ says it's x64 only. JSON indexes on `$[*]` paths are still rejected. Aspire's matching `RunAsEmulator()` API is merged on `main` (milestone 17.1) but **not in any released package yet** (latest is 17.0.1) [8][9][10].

## Findings

### 1. The image

| Item | Value | Source |
|---|---|---|
| Name | Azure SQL Database container (image label `com.microsoft.product`) | [2], local `docker image inspect` |
| MCR repo | `mcr.microsoft.com/mssql/azure-sql-db-server` (listed in the MCR `_catalog`) | [5], `curl -s https://mcr.microsoft.com/v2/_catalog` |
| Tags | Only `latest`, which can change (`curl -s https://mcr.microsoft.com/v2/mssql/azure-sql-db-server/tags/list` → `{"tags":["latest"]}`) | [5], [8] |
| Digest pulled on 2026-12-08 | `sha256:2d19877a3d2e3fa1bc189a047513649490dde56e01072c41975c8522f1ae5601`, image created 2026-11-27, label `com.microsoft.version=18.0.256.6210` | local `docker pull` / `docker image inspect` |
| Status | Public preview. Private preview was announced 2026-07-23 | [1][2][12] |
| Announced | Ignite 2026: "What's new across Microsoft SQL" (2026-11-16) and "Build locally with Azure SQL Database container, now in public preview" (2026-11-17) | [1][2] |
| Tooling | Provisioning from the VS Code MSSQL extension and SSMS 22.12.1 (preview). Also `npx skills add microsoft/microsoft-sql` | [1][2][11] |

I didn't open the Ignite 2026 Book of News page itself, so **its exact wording is unverified**. The two Azure SQL Dev Corner posts and the Learn quickstart are the primary sources used here.

### 2. Engine, architectures, licence, limits

- **Engine:** "runs the Azure SQL Database engine, not the SQL Server container image" [3]. Verified locally: `@@VERSION` = `Microsoft SQL Azure (RTM) - 12.0.2000.8  Nov 27 2026`, `SERVERPROPERTY('EngineEdition')` = 5, `Edition` = `SQL Azure`, and `DATABASEPROPERTYEX(..., 'Edition'/'ServiceObjective')` = `Hyperscale` / `HS_Gen5_8`. The startup log says `The new edition is [SQL DB Developer Edition]`. The Ignite post calls it "an always up-to-date local container" [1]. How often `latest` gets rebuilt is **not documented**.
- **Architectures:** native `linux/amd64` and `linux/arm64`, including Apple Silicon [2][3][4]. Verified: `docker manifest inspect` lists `arm64` and `amd64`, and the image pulled on this Mac is `arm64`, so it doesn't need Rosetta. The docs also list Podman, WSL containers and Apple `container` on macOS 26 as runtimes [3].
- **Requirements:** 2 CPU cores, 4 GB of memory, 10 GB of disk [2][3].
- **Licence:** "free for local development and testing. You don't need an Azure subscription or a credit card" [3]. Production use isn't allowed [3][6]. `ACCEPT_EULA=Y` is required, and the container won't start without it [3][4]. The container ships `/EULA-Container.txt`, Microsoft's generic container licence, which defers to each component's own licence terms (read locally). **I couldn't find engine-specific licence terms published separately.**
- **Not available (FAQ):** auditing, `BACKUP`/`RESTORE` (T-SQL and managed), Change Data Capture, Change Event Streaming, Global Query, Always Encrypted with secure enclaves, and Azure Key Vault integration (TDE and Always Encrypted) [6].
- **x64 only during the preview (FAQ):** full-text search, and PolyBase Parquet (`OPENROWSET`, `CREATE EXTERNAL TABLE`, CETAS) [6]. The get-started page adds "extensibility runtimes" to the ARM64 gap [4]. **My ARM64 test contradicts the full-text part:** see the table below.
- **Included (FAQ):** rowstore, columnstore, in-memory, Query Store, XEvents, XML/JSON, Entra auth, row-level security and dynamic data masking, basic Always Encrypted, TDE, Change Tracking, Ledger, CLR types, AI functions [6].
- **Usage notes:** use a separate connection per database. Don't switch databases with `USE` [3][8]. Requests to create a database go through a "Management Service" shim, according to the container logs.

## Feature support table vs SQL Server 2025 CU11

The "Azure SQL DB container" column comes from tests I ran on 2026-12-08 against the `arm64` image above (`sqlcmd -I`, port 1750, a throwaway container removed afterwards). The SQL Server 2025 CU11 column comes from the repo's own findings and the Learn docs.

| Feature | SQL Server 2025 CU11 (repo's container) | Azure SQL DB container (tested) | Notes / source |
|---|---|---|---|
| `SELECT TOP(n) WITH APPROXIMATE ... FROM VECTOR_SEARCH(TABLE=, COLUMN=, SIMILAR_TO=, METRIC=)` | Fails with error 102 | **Works**, including EF's parameterised shape (`sp_executesql` with `TOP(@n)` and a `@q vector(4)` parameter) | Learn: the latest vector index version is for Azure SQL DB, Fabric and MI with the Always-up-to-date policy [7] |
| v3 vector index (`build_parameters.Version = 3`) | Earlier version: the table becomes read-only | **Version 3.** `INSERT`, `UPDATE` and `DELETE` work after the index is created | [7] "Full DML support" |
| Vector index on a small table | Works with the repo's 8 rows | **Fails: Msg 42266, at least 100 rows with non-NULL vectors are needed.** The failed create also leaves a disabled `VECTOR` index entry in `sys.indexes` | Documented minimum in [7] |
| `PREVIEW_FEATURES` database-scoped config | Needed for vector indexes | Accepted (`ALTER DATABASE SCOPED CONFIGURATION SET PREVIEW_FEATURES = ON` succeeds, value 1). Not needed for Azure SQL DB [7] | tested |
| Native `json` type | Yes | Yes | tested |
| `JSON_CONTAINS(col, 'B2', '$[*].Sku')` | Yes | Yes | tested |
| `CREATE JSON INDEX ... FOR (N'$[*].Sku')` | Msg 13683 | **Still Msg 13683** "Invalid JSON paths in JSON index" (also for `$.Lines[*].Sku`). `FOR (N'$')` and `FOR (N'$.Customer')` work | The CREATE JSON INDEX docs don't document array wildcards; `OPTIMIZE_FOR_ARRAY_SEARCH = ON` is the documented array option [13] |
| Full-text search | Not in the stock Linux image (repo adds `mssql-server-fts` and runs under amd64/Rosetta) | **Works on arm64 in this build:** `FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')` = 1, `CREATE FULLTEXT CATALOG`/`INDEX` succeed, `CONTAINS(..., N'fox')` returns the row | The FAQ says x64 only during the preview [6]. Treat arm64 FTS as **working but not officially supported** for now |
| Compatibility level 170 | Yes | Yes (`master` and new databases = 170) | tested |
| Temporal tables | Yes | Yes (system-versioned table; an update writes one history row) | tested |

## Aspire integration

- **Aspire 13.6.5 and 17.0.1 (released):** `AddAzureSqlServer(...).RunAsContainer()` still runs **SQL Server** (`mcr.microsoft.com/mssql/server`). The 17.0.1 package's XML docs contain only `RunAsContainer`; there is no `RunAsEmulator` and no `azure-sql-db-server` string (checked by unpacking `aspire.hosting.azure.sql.17.0.1.nupkg`). NuGet versions go up to 17.0.1 [10].
- **Aspire `main` / milestone 17.1 (unreleased):** PR microsoft/aspire#22809, "Add RunAsEmulator for Azure SQL Database preview container", was merged on 2026-12-03 [9]. It adds:

  ```csharp
  public static IResourceBuilder<AzureSqlServerResource> RunAsEmulator(
      this IResourceBuilder<AzureSqlServerResource> builder,
      Action<IResourceBuilder<SqlServerServerResource>>? configureContainer = null)
  ```

  It uses `mcr.microsoft.com/mssql/azure-sql-db-server:latest` (`AzureSqlEmulatorContainerImageTags`), reuses the SQL Server container plumbing (generated `sa` password, health check, database creation against `master`, `WithDataVolume` at `/var/opt/mssql`), adds `EmulatorResourceAnnotation`, and has no effect when publishing. `RunAsContainer()` is unchanged and still SQL Server. The README recommends pinning a digest with `WithImageSHA256`, because only the `latest` tag is published [8][9]. TypeScript: `addAzureSqlServer("sql").runAsEmulator()` [8].
- **Before 17.1 ships (unverified, not run):** `RunAsContainer` should be able to point at the new image by overriding it in the callback (`WithImageRegistry("mcr.microsoft.com").WithImage("mssql/azure-sql-db-server").WithImageTag("latest")`), since the PR says `RunAsEmulator` only "swaps the image" on the same plumbing [9]. I didn't run this through Aspire.

## Impact on this repo's workarounds

| Workaround | With the Azure SQL DB container |
|---|---|
| `VectorSearch` / `FullTextSearch` skip `VectorSearch()...WithApproximate()` through `Common/VectorSearchSyntax.IsUnsupported` (error 102) | **Removed:** the query runs. The skip helper can stay as a safety net or be deleted. |
| `VectorSearch/Program.cs` creates the table, inserts rows, *then* adds the vector index, because the table becomes read-only | **No longer needed** for read-only reasons (v3 index, full DML). **New blocker:** the `AddVectorIndex` migration fails with Msg 42266 because `SampleArticles` has only 8 rows; it needs at least 100 non-NULL vectors. The sample would need to seed 100+ rows (for example, padding with generated filler vectors) before creating the index. `FullTextSearch` doesn't create a vector index, so it isn't affected. |
| `PREVIEW_FEATURES = ON` in the `AddVectorIndex` migration | Harmless (accepted), not required on Azure SQL DB [7]. Keep it if the samples should still run on SQL Server 2025. |
| `ComplexTypes11` only scripts the `$[*].Sku` JSON index (`CollectionIndexContext`) | **Not removed:** the Azure SQL engine also rejects it with Msg 13683. |
| `AppHost/SqlServer/Dockerfile` (adds `mssql-server-fts`, `--platform=linux/amd64`, Rosetta note in the readme) | **Removable on this Mac in practice** (native arm64, FTS works in the 2026-11-27 build), but the FAQ says FTS is x64 only during the preview [6], so a future `latest` could drop or change it. On x64 hosts, FTS is officially supported. |
| SQL Server 2025 for `json`, `JSON_CONTAINS`, compat level 170, temporal tables | All present. |

Likely AppHost change once Aspire 17.1 ships (not compiled; the package isn't on NuGet yet):

```csharp
builder
    .AddAzureSqlServer("sql")
    .RunAsEmulator(sql => sql
        .WithPassword(password)
        .WithHostPort(1700)
        .WithImageSHA256("2d19877a3d2e3fa1bc189a047513649490dde56e01072c41975c8522f1ae5601") // only `latest` is published
        .WithLifetime(ContainerLifetime.Persistent));
```

Also bump `Aspire.Hosting.Azure.Sql` in `Directory.Packages.props` and delete `AppHost/SqlServer/`. Other things to check when switching:

- The persistent container on port 1700 holds SQL Server data files. Recreate it rather than reuse the volume.
- `Common/DbConnectionFactory` must connect straight to each sample database. Switching with `USE` isn't supported [3].
- The FAQ doesn't list SQL Server features such as cross-database queries or SQL Agent [6]. The samples' behaviour on those isn't verified.
- The image is preview-only and its tag can change, so pin the digest for repeatable runs [2][8].

## Sources

1. Anna Hoffman, "What's new across Microsoft SQL at Microsoft Ignite 2026", Azure SQL Dev Corner, 2026-11-16: https://devblogs.microsoft.com/azure-sql/whats-new-across-microsoft-sql-at-microsoft-ignite-2026/
2. Vandana Mahtani, "Build locally with Azure SQL Database container, now in public preview", Azure SQL Dev Corner, 2026-11-17: https://devblogs.microsoft.com/azure-sql/build-locally-with-azure-sql-database-container-now-in-public-preview/
3. Microsoft Learn, "Quickstart: Azure SQL Database container" (ms.date 2026-12-06): https://learn.microsoft.com/en-us/azure/azure-sql/database/azure-sql-database-container-quickstart
4. Azure SQL Developer Hub, "Get started" (container prerequisites): https://microsoft.github.io/azure-sql-dev-hub/container/get-started.html (via https://aka.ms/azuresqldb-container)
5. MCR registry: https://mcr.microsoft.com/v2/mssql/azure-sql-db-server/tags/list, catalog https://mcr.microsoft.com/v2/_catalog, listing https://mcr.microsoft.com/artifact/mar/mssql/azure-sql-db-server
6. Azure SQL Developer Hub, "Azure SQL Database container FAQ": https://microsoft.github.io/azure-sql-dev-hub/container/faq.html
7. Microsoft Learn, "CREATE VECTOR INDEX" (latest version, DML support, 100-row minimum, Msg 42266): https://learn.microsoft.com/en-us/sql/t-sql/statements/create-vector-index-transact-sql (source: https://github.com/MicrosoftDocs/sql-docs/blob/live/docs/t-sql/statements/create-vector-index-transact-sql.md)
8. microsoft/aspire `src/Aspire.Hosting.Azure.Sql/README.md` and `AzureSqlEmulatorContainerImageTags.cs` / `AzureSqlExtensions.cs` on `main`: https://github.com/microsoft/aspire/tree/main/src/Aspire.Hosting.Azure.Sql
9. microsoft/aspire PR #22809, "Add RunAsEmulator for Azure SQL Database preview container" (merged 2026-12-03, milestone 17.1): https://github.com/microsoft/aspire/pull/22809
10. NuGet, Aspire.Hosting.Azure.Sql versions (latest 17.0.1): https://api.nuget.org/v3-flatcontainer/aspire.hosting.azure.sql/index.json and https://www.nuget.org/packages/Aspire.Hosting.Azure.Sql
11. "Announcing SQL Server Management Studio 22.12.1", SQL Server blog: https://techcommunity.microsoft.com/blog/sqlserver/announcing-sql-server-management-studio-22-12-1/4574204
12. Azure SQL Database container private preview, Azure SQL Dev Corner, 2026-07-23: https://devblogs.microsoft.com/azure-sql/azure-sql-database-container-prpr/
13. Microsoft Learn, "CREATE JSON INDEX" (ms.date 2026-10-14): https://learn.microsoft.com/en-us/sql/t-sql/statements/create-json-index-transact-sql (source: https://github.com/MicrosoftDocs/sql-docs/blob/live/docs/t-sql/statements/create-json-index-transact-sql.md)

Local evidence: `docker pull`/`docker image inspect`/`docker manifest inspect` of the image above, plus T-SQL probes run with the bundled `sqlcmd` in a throwaway container on `127.0.0.1:1750` (removed afterwards). Probe scripts: `/private/tmp/claude-501/s/021815629623/scratchpad/sqltests/`.

## Applied

2026-12-08: the AppHost now runs this image through `RunAsContainer` (Aspire 13.6.5) by overriding the registry, image and digest in the callback, and `AppHost/SqlServer/` is gone. `VectorSearch` seeds 100 rows, and both samples run `VECTOR_SEARCH` with no skips. One extra finding: with `WITH APPROXIMATE`, the optimizer still chooses by cost. It scans the table at 100 rows and only switched to the DiskANN index between 2,000 and 5,000 rows in a probe.
