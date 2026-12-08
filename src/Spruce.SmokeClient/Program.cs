using Spruce.Ipc;

// Spruce.SmokeClient [--expect-refused] [--timeout=<seconds>]
// Exit 0: hello accepted (or, with --expect-refused, the helper refused this client as unauthorized).
// Exit 1: the opposite of what was expected. Exit 2: bad arguments. Exit 3: no helper to talk to (timeout, pipe missing).
var expectRefused = false;
var timeout = TimeSpan.FromSeconds(15);
foreach (var a in args)
{
    if (a == "--expect-refused") expectRefused = true;
    else if (a.StartsWith("--timeout=", StringComparison.Ordinal) && int.TryParse(a["--timeout=".Length..], out var s) && s is > 0 and <= 300)
        timeout = TimeSpan.FromSeconds(s);
    else
    {
        Console.Error.WriteLine("Usage: Spruce.SmokeClient [--expect-refused] [--timeout=<seconds>]");
        return 2;
    }
}

Console.WriteLine($"client: {Environment.ProcessPath}");
try
{
    using var cts = new CancellationTokenSource(timeout);
    var (client, hello) = await NamedPipeTransport.ConnectClientAsync("0.0.0-smoke", timeout, cts.Token);
    await using (client)
    {
        Console.WriteLine($"hello: protocol {hello.ProtocolVersion}, helper {hello.HelperVersion}, elevated {hello.Elevated}, capabilities {string.Join(',', hello.Capabilities)}");
        // One read-only request past hello, so the session is shown to work, not only the handshake.
        var runs = await client.ListRunsAsync(cts.Token);
        Console.WriteLine($"listRuns: {runs.Runs.Count} run(s)");
    }
    if (expectRefused)
    {
        Console.Error.WriteLine("FAIL: the helper accepted a client it should have refused.");
        return 1;
    }
    Console.WriteLine("OK: accepted.");
    return 0;
}
catch (HelperException e) when (e.Code == IpcErrorCode.Unauthorized)
{
    Console.WriteLine($"refused: {e.Message}");
    if (expectRefused)
    {
        Console.WriteLine("OK: refused as expected.");
        return 0;
    }
    Console.Error.WriteLine("FAIL: the helper refused this client.");
    return 1;
}
catch (Exception e) when (e is TimeoutException or OperationCanceledException or IOException or HelperException)
{
    Console.Error.WriteLine($"FAIL: could not reach the helper: {e.GetType().Name}: {e.Message}");
    return 3;
}
