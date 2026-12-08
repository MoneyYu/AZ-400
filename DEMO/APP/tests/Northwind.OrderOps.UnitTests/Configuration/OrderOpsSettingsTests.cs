namespace Northwind.OrderOps.UnitTests.Configuration;

public class OrderOpsSettingsTests
{
    private static OrderOpsSettings From(params (string Key, string? Value)[] values) =>
        OrderOpsSettings.From(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value)))
            .Build());

    [Fact]
    public void An_empty_configuration_means_local_files_and_no_telemetry_export()
    {
        var settings = From();

        Assert.Equal(OrderOpsMode.Auto, settings.Mode);
        Assert.False(settings.UseAzureStorage);
        Assert.False(settings.UseAppConfiguration);
        Assert.False(settings.UseAzureMonitor);
        Assert.Null(settings.ConfigurationProblem);
        Assert.Equal(("attachments", "orders", "products"), (settings.BlobContainer, settings.OrdersTable, settings.ProductsTable));
    }

    [Theory]
    [InlineData("OrderOps:Storage:ConnectionString")]
    [InlineData("ConnectionStrings:Storage")]
    [InlineData("Storage:ConnectionString")]
    [InlineData("AZURE_STORAGE_CONNECTION_STRING")]
    public void Every_documented_name_for_the_storage_connection_string_works(string key)
    {
        var settings = From((key, "UseDevelopmentStorage=true"));

        Assert.True(settings.UseAzureStorage);
        Assert.Equal("UseDevelopmentStorage=true", settings.StorageConnectionString);
    }

    [Fact]
    public void The_most_specific_name_wins_and_blank_values_fall_through()
    {
        var settings = From(
            ("OrderOps:Storage:ConnectionString", "   "),
            ("ConnectionStrings:Storage", "  from-connection-strings  "),
            ("AZURE_STORAGE_CONNECTION_STRING", "from-environment"));

        Assert.Equal("from-connection-strings", settings.StorageConnectionString);
    }

    [Theory]
    [InlineData("OrderOps:AppConfiguration:ConnectionString")]
    [InlineData("ConnectionStrings:AppConfig")]
    [InlineData("AZURE_APPCONFIGURATION_CONNECTION_STRING")]
    public void Every_documented_name_for_the_app_configuration_connection_string_works(string key)
    {
        var settings = From((key, "Endpoint=https://appcs-demo.azconfig.io;Id=x;Secret=placeholder"));

        Assert.True(settings.UseAppConfiguration);
        Assert.False(settings.UseAzureStorage);
    }

    [Fact]
    public void An_endpoint_or_an_account_name_alone_selects_the_managed_identity_path()
    {
        var settings = From(
            ("OrderOps:Storage:AccountName", "stdemo"),
            ("OrderOps:AppConfiguration:Endpoint", "https://appcs-demo.azconfig.io"));

        Assert.True(settings.UseAzureStorage);
        Assert.True(settings.UseAppConfiguration);
        Assert.Null(settings.StorageConnectionString);
        Assert.Null(settings.AppConfigConnectionString);
    }

    [Fact]
    public void Application_insights_is_read_from_the_standard_variable_first()
    {
        var settings = From(
            ("OrderOps:ApplicationInsights:ConnectionString", "InstrumentationKey=00000000-0000-0000-0000-000000000000;from=settings"),
            ("APPLICATIONINSIGHTS_CONNECTION_STRING", "InstrumentationKey=00000000-0000-0000-0000-000000000000;from=variable"));

        Assert.True(settings.UseAzureMonitor);
        Assert.EndsWith("from=variable", settings.ApplicationInsightsConnectionString, StringComparison.Ordinal);
        Assert.True(From(("OrderOps:ApplicationInsights:ConnectionString", "InstrumentationKey=00000000-0000-0000-0000-000000000000")).UseAzureMonitor);
    }

    [Theory]
    [InlineData("Auto", OrderOpsMode.Auto)]
    [InlineData("local", OrderOpsMode.Local)]
    [InlineData("AZURE", OrderOpsMode.Azure)]
    [InlineData("hybrid", OrderOpsMode.Auto)]
    [InlineData("", OrderOpsMode.Auto)]
    public void The_mode_ignores_case_and_an_unknown_value_means_auto(string text, OrderOpsMode expected) =>
        Assert.Equal(expected, From(("OrderOps:Mode", text)).Mode);

    [Fact]
    public void Local_mode_ignores_every_azure_setting()
    {
        var settings = From(
            ("OrderOps:Mode", "Local"),
            ("OrderOps:Storage:ConnectionString", "UseDevelopmentStorage=true"),
            ("OrderOps:AppConfiguration:ConnectionString", "Endpoint=https://appcs-demo.azconfig.io;Id=x;Secret=placeholder"),
            ("APPLICATIONINSIGHTS_CONNECTION_STRING", "InstrumentationKey=00000000-0000-0000-0000-000000000000"));

        Assert.False(settings.UseAzureStorage);
        Assert.False(settings.UseAppConfiguration);
        Assert.False(settings.UseAzureMonitor);
        Assert.Null(settings.ConfigurationProblem);
    }

    [Fact]
    public void Azure_mode_without_storage_is_a_configuration_problem_that_readiness_reports()
    {
        Assert.Contains("OrderOps:Storage:ConnectionString", From(("OrderOps:Mode", "Azure")).ConfigurationProblem, StringComparison.Ordinal);
        Assert.Null(From(("OrderOps:Mode", "Azure"), ("OrderOps:Storage:ConnectionString", "UseDevelopmentStorage=true")).ConfigurationProblem);
        Assert.Null(From(("OrderOps:Mode", "Auto")).ConfigurationProblem);
    }

    [Fact]
    public void Container_and_table_names_can_be_changed_for_a_second_environment()
    {
        var settings = From(
            ("OrderOps:BlobContainer", "attachments-canary"),
            ("OrderOps:OrdersTable", " ordersCanary "),
            ("OrderOps:ProductsTable", ""));

        Assert.Equal(("attachments-canary", "ordersCanary", "products"), (settings.BlobContainer, settings.OrdersTable, settings.ProductsTable));
    }
}
