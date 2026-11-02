using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// One socket of Lô Đề's live board (get-bid's lodeWsEndpoint; docs/HOP-DONG-LO-DE.md §3.9): the client opens it while
/// live-schedule says RUNNING (LC:98-114), sends <c>{"command":1}</c> at its opening and <c>{"command":2}</c> every minute
/// (WSH:283-296), answered <c>{"command":2,"data":"PONG"}</c>. Its board is today's stations,
/// <c>{"command":1,"data":{"yyyyMMdd-mien-code":{"n","s","p1"…"p8"}}}</c> — each prize's numbers joined with ","
/// (LC:803-846) —, sent at the opening, when asked, and again every <see cref="PushEvery"/>, changed or not: the client's popup
/// clears its board a second after the socket opens (LC:921-928, LodeResultLive.ts:84-88) and each time it is opened again
/// (LC:901-906), so a board sent once was lost until the next change (owner, 2026-10-29: "the live box loads for ~15 s"). A
/// station whose sheet is kept (its two sources agreed, <see cref="LoDeClassicDriver"/>) shows that sheet; one still being drawn
/// shows what the two live feeds show the same (<see cref="LoDeLiveDrawing"/>), each prize's numbers from the left, "" for a
/// prize with none yet: its cells keep turning (LodeResultNumber.ts). Read only; a draining host closes it with 1012 and the
/// client opens another.
/// </summary>
internal sealed partial class LoDeClassicLiveSocket(
    WebSocket socket, LoDeClassicStore classic, LoDeLiveDrawing drawing, DatabaseWork database, BusinessCalendar calendar, SocketDrain drain, TimeProvider time, ILogger logger)
    : IDisposable
{
    public static readonly TimeSpan PushEvery = TimeSpan.FromSeconds(3);

    private const int MostFrame = 1024;

    private static readonly byte[] Pong = """{"command":2,"data":"PONG"}"""u8.ToArray();

    private readonly SemaphoreSlim _sending = new(1, 1);

    // Read once: a socket lives a live window at most, and the calendar changes seldom.
    private Dictionary<string, LoDeStation>? _stations;

    public void Dispose() => _sending.Dispose();

    public async Task RunAsync(CancellationToken aborted)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var pushing = PushAsync(stop.Token);
        try
        {
            await ReceiveAsync(stop.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // The client went, or the host stops: nothing to tell.
        }
        finally
        {
            await stop.CancelAsync();
            await pushing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ReceiveAsync(CancellationToken stop)
    {
        var buffer = new byte[MostFrame];
        while (socket.State == WebSocketState.Open)
        {
            var length = 0;
            var tooLong = false;
            ValueWebSocketReceiveResult received;
            do
            {
                // A frame longer than the client's ever is: read to its end, and dropped.
                if (length == buffer.Length)
                {
                    tooLong = true;
                    length = 0;
                }

                received = await socket.ReceiveAsync(buffer.AsMemory(length), stop);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            if (received.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, stop);
                return;
            }

            if (tooLong)
            {
                continue;
            }

            switch (CommandOf(buffer.AsSpan(0, length)))
            {
                case 2:
                    await SendAsync(Pong, stop);
                    break;

                case 1:
                    await ShowAsync(stop);
                    break;
            }
        }
    }

    private async Task PushAsync(CancellationToken stop)
    {
        try
        {
            await ShowAsync(stop);
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(PushEvery, time, stop);
                if (drain.IsDraining)
                {
                    await socket.CloseOutputAsync((WebSocketCloseStatus)1012, "restart", stop);
                    return;
                }

                await ShowAsync(stop);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Over.
        }
    }

    /// <summary>Today's board, read now and sent.</summary>
    private async Task ShowAsync(CancellationToken stop)
    {
        string board;
        try
        {
            var today = calendar.BusinessDayOf(time.GetUtcNow());
            var stations = _stations ??= (await database.BoundedAsync(classic.ReadStationsAsync, stop)).ToDictionary(station => station.Code);
            var sheets = await database.BoundedAsync(ct => classic.ReadSheetsOfDayAsync(today, ct), stop);
            var data = new JsonObject();
            foreach (var kept in sheets)
            {
                if (stations.TryGetValue(kept.Station, out var station))
                {
                    data[LoDeClassicRest.LiveKeyOf(today, station)] = BoardOf(station, kept.Sheet.Layout, kept.Sheet.NumbersOf);
                }
            }

            // A kept sheet is the sheet: what the live feeds show only stands in until there is one.
            foreach (var (code, shown) in drawing.BoardsOf(today))
            {
                if (stations.TryGetValue(code, out var station) && station.DrawsOn(today) && !data.ContainsKey(LoDeClassicRest.LiveKeyOf(today, station)))
                {
                    data[LoDeClassicRest.LiveKeyOf(today, station)] = BoardOf(station, shown.Layout, shown.NumbersOf);
                }
            }

            board = new JsonObject { ["command"] = 1, ["data"] = data }.ToJsonString();
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.Unread(logger, DatabaseWork.Describe(ex));
            return;
        }

        await SendAsync(Encoding.UTF8.GetBytes(board), stop);
    }

    /// <summary>A station on the board: its name, the special, each prize's numbers joined with "," (the eighth only where there is one).</summary>
    private static JsonObject BoardOf(LoDeStation station, SheetLayout layout, Func<Prize, IReadOnlyList<string>> numbersOf)
    {
        string Joined(Prize prize) => string.Join(',', numbersOf(prize));
        var board = new JsonObject
        {
            ["n"] = station.Name,
            ["s"] = Joined(Prize.Special),
            ["p1"] = Joined(Prize.First),
            ["p2"] = Joined(Prize.Second),
            ["p3"] = Joined(Prize.Third),
            ["p4"] = Joined(Prize.Fourth),
            ["p5"] = Joined(Prize.Fifth),
            ["p6"] = Joined(Prize.Sixth),
            ["p7"] = Joined(Prize.Seventh),
        };
        if (layout.TierOf(Prize.Eighth) is not null)
        {
            board["p8"] = Joined(Prize.Eighth);
        }

        return board;
    }

    private static int? CommandOf(ReadOnlySpan<byte> frame)
    {
        try
        {
            return JsonNode.Parse(frame) is JsonObject json && json["command"] is JsonValue value && value.TryGetValue<int>(out var command) ? command : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task SendAsync(byte[] frame, CancellationToken stop)
    {
        await _sending.WaitAsync(stop);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(frame, WebSocketMessageType.Text, true, stop);
            }
        }
        finally
        {
            _sending.Release();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề live board: today's sheets could not be read: {Reason}; the board is sent again at its next time")]
        public static partial void Unread(ILogger logger, string reason);
    }
}
