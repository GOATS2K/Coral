using Coral.TestProviders;
using Xunit;

namespace Coral.Api.Tests;

[CollectionDefinition(nameof(DatabaseCollection))]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
}
