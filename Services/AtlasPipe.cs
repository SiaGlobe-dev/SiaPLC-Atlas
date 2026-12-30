/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaPLCAtlas.Services;

/// <summary>Локальный именованный канал \\.\pipe\sia.atlas для диагностических команд окна.</summary>
public sealed class AtlasPipe : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Func<JsonObject, CancellationToken, Task<JsonObject>>? _handler;
    private int _commands;

    public AtlasPipe(string pipeName)
    {
        PipeName = string.IsNullOrWhiteSpace(pipeName) ? "sia.atlas" : pipeName.Trim();
    }

    public string PipeName { get; }
    public int CommandCount => Volatile.Read(ref _commands);
    public event Action<int>? CommandCountChanged;

    public void Start(Func<JsonObject, CancellationToken, Task<JsonObject>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 4,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_stop.Token);
                var connected = server;
                server = null;
                _ = Task.Run(() => ServeAsync(connected));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception error)
            {
                FileLogger.Write("канал " + PipeName + ": " + error.Message);
                try { await Task.Delay(200, _stop.Token); }
                catch (OperationCanceledException) { break; }
            }
            finally { server?.Dispose(); }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        try
        {
            using var reader = new StreamReader(server, new UTF8Encoding(false), false, 8192, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true };
            while (server.IsConnected && !_stop.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync();
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonObject answer;
                try
                {
                    var request = JsonNode.Parse(line) as JsonObject ?? new JsonObject();
                    int count = Interlocked.Increment(ref _commands);
                    CommandCountChanged?.Invoke(count);
                    answer = _handler is null
                        ? new JsonObject { ["ok"] = false, ["error"] = "handler not ready" }
                        : await _handler(request, _stop.Token)
                          ?? new JsonObject { ["ok"] = false, ["error"] = "empty response" };
                }
                catch (Exception error)
                {
                    answer = new JsonObject { ["ok"] = false, ["error"] = error.Message };
                }
                await writer.WriteLineAsync(answer.ToJsonString());
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Клиент мог закрыть канал раньше ответа.
        }
        finally { try { server.Dispose(); } catch { } }
    }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch { }
        try { _stop.Dispose(); } catch { }
    }
}
