using Xunit;

namespace OrderService.Tests;

[CollectionDefinition("SharedSqlite", DisableParallelization = true)]
public sealed class SharedDatabaseCollection;