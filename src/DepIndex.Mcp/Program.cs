namespace DepIndex.Mcp;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var app = await McpHost.StartAsync(args);
        await app.WaitForShutdownAsync();
    }
}
