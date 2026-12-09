var builder = DistributedApplication.CreateBuilder(args);

var password = builder.AddParameter("password", secret: true, value: "yourStrong(!)Password");

// Locally this runs as a container; publishing provisions Azure SQL instead.
// Common/DbConnectionFactory connects with a fixed port and password, so both are pinned here.
// RunAsContainer defaults to the SQL Server image, so the callback swaps in the Azure SQL Database
// container (public preview, dev/test only): the Azure SQL engine, native on arm64, with EF Core 11's
// VECTOR_SEARCH ... WITH APPROXIMATE syntax, writable vector indexes, and full-text search. The image
// only publishes a moving `latest` tag, so it's pinned by digest for repeatable runs.
builder
    .AddAzureSqlServer("sql")
    .RunAsContainer(sql => sql
        .WithImageRegistry("mcr.microsoft.com")
        .WithImage("mssql/azure-sql-db-server")
        .WithImageSHA256("2d19877a3d2e3fa1bc189a047513649490dde56e01072c41975c8522f1ae5601")
        .WithPassword(password)
        .WithHostPort(1700)
        .WithLifetime(ContainerLifetime.Persistent));

// Only the CosmosDb sample uses this. RunAsEmulator runs the Linux-based (vNext) emulator, which is
// native on ARM64. Common/DbConnectionFactory.CreateCosmos() connects to the fixed gateway port over
// plain HTTP, so the emulator doesn't get Aspire's HTTPS developer certificate
// (WithoutHttpsCertificate is an evaluation API: ASPIRECERTIFICATES001 is suppressed in AppHost.csproj).
builder
    .AddAzureCosmosDB("cosmos")
    .RunAsEmulator(emulator => emulator
        .WithGatewayPort(8081)
        .WithDataExplorer(1234)
        .WithoutHttpsCertificate()
        .WithLifetime(ContainerLifetime.Persistent));

builder.Build().Run();
