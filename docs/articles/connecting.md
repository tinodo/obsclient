---
title: Connecting to OBS Studio
---

# Connecting to OBS Studio

> [!NOTE]
> This article is about connecting `ObsClient`, the protocol as it is. [`ObsModel`](model.md#the-connection-and-scene-collections) connects with its own `ConnectAsync`, which returns when the model is complete: see [Two ways to work with OBS Studio](two-ways.md).

## Connect

```csharp
using OBSStudioClient;
using OBSStudioClient.Enums;

using var client = new ObsClient();

bool connected = await client.ConnectAsync(
    autoReconnect: true,
    password: "your-password",
    hostname: "localhost",
    port: 4455,
    eventSubscription: EventSubscriptions.All);
```

| Parameter | Default | Meaning |
| --- | --- | --- |
| `autoReconnect` | `false` | Keep trying to connect again when the connection is lost, or could not be made. See [Reconnecting](#reconnecting). |
| `password` | `""` | The password of the WebSocket server. Empty connects without authentication. |
| `hostname` | `"localhost"` | The machine that runs OBS Studio. |
| `port` | `4455` | The port of the WebSocket server, 1 to 65535. |
| `eventSubscription` | `All` | The events to receive. See [Handling events](events.md#choosing-the-events-you-receive). |
| `cancellationToken` | none | Ends the attempt. See [Cancelling a connection attempt](#cancelling-a-connection-attempt). |

The client connects over a plain `ws://` connection.

### What the result means

[`ConnectAsync`](xref:OBSStudioClient.ObsClient.ConnectAsync*) completes when the handshake with OBS Studio is done, so you can send a
request as soon as it returns.

| Result | When |
| --- | --- |
| `true` | OBS Studio accepted the session. `ConnectionState` is `Connected`. |
| `false` | OBS Studio could not be reached (an attempt is given up after 2 seconds), accepted the connection but did not complete the handshake within 10 seconds, refused the password, or `Disconnect()` was called in the meantime. |

Nothing is thrown for these: check the result. An exception means that an argument cannot be right: an
`ArgumentOutOfRangeException` when `port` is not between 1 and 65535, an `ArgumentException` when `hostname` is not a valid host name,
or that you cancelled the attempt, see below.

### Cancelling a connection attempt

Cancelling the `cancellationToken` ends the attempt as `Disconnect()` would: the connection that is being opened is closed, and
`AutoReconnect` is switched off, so that the client does not go on trying behind your back. `ConnectAsync` then throws an
`OperationCanceledException`; it does not return `false`, which is for an attempt that failed. Whichever comes first decides: a token
that is cancelled while the call is still under way ends the attempt, and a token that is cancelled after `ConnectAsync` completed has no
effect on the connection.

```csharp
using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));

try
{
    await client.ConnectAsync(autoReconnect: true, cancellationToken: cancellation.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Gave up connecting.");
}
```

> [!NOTE]
> When the client is not `Disconnected`, `ConnectAsync` does nothing and returns `true`. To connect with other settings,
> call `Disconnect()` and wait until `ConnectionState` is `Disconnected` (it is closed asynchronously) before you connect again.
> This holds for a call that overlaps another one that is still connecting too: only the first call connects, and the result of the
> second one says nothing about whether the first one succeeds (wait for `ConnectionState` to be `Connected`, or for the first call).

## The state of the connection

[`ObsClient.ConnectionState`](xref:OBSStudioClient.ObsClient.ConnectionState) is one of:

| State | Meaning |
| --- | --- |
| `Disconnected` | There is no connection. |
| `Connecting` | The connection is being opened. |
| `Authenticating` | The connection is open and the handshake, which includes the authentication, is in progress. |
| `Connected` | OBS Studio has accepted the session: requests can be sent and events are received. |
| `Disconnecting` | The connection is being closed. |

Requests are only sent in the `Connected` state. At any other time a request fails with an
[`ObsClientException`](xref:OBSStudioClient.Exceptions.ObsClientException) (`Not connected.`).

## Watching the connection

`ObsClient` implements `INotifyPropertyChanged`, and raises [`ConnectionClosed`](xref:OBSStudioClient.ObsClient.ConnectionClosed)
when a connection ends, for whatever reason, including a `Disconnect()` of your own.

```csharp
client.PropertyChanged += (_, e) =>
{
    if (e.PropertyName == nameof(ObsClient.ConnectionState))
    {
        Console.WriteLine($"State: {client.ConnectionState}");
    }
};

client.ConnectionClosed += (_, e) =>
    Console.WriteLine($"Closed: {e.WebSocketCloseCode} {e.WebSocketCloseDescription}");
```

A request that is waiting for its response when the connection ends fails at once with an `ObsClientException`; it does not
wait for its timeout. `ConnectionClosed` is raised by the dispatcher of the client, after the events that arrived before the
connection ended (see [Handling events](events.md#rules-for-handlers)). `PropertyChanged` is raised on the thread that causes the
change, which is often the one that reads from the socket, so keep that handler short and do not wait for a response from OBS Studio in it.

## Reconnecting

With `AutoReconnect` set to `true` the client tries to connect again, every 3 seconds, as long as it is `Disconnected`:

- when OBS Studio closed the connection, or OBS Studio itself closed,
- when a message of yours was refused, or the password was wrong,
- when the first attempt of `ConnectAsync` did not succeed.

```csharp
client.AutoReconnect = true;    // can be switched on at any time
```

The events you chose are subscribed to again each time. `Disconnect()` sets `AutoReconnect` to `false`; set it to `true` again to
have the client reconnect.

An OBS Studio user can end your session with the **Kick** button of the session list. The connection then closes with
`WebSocketCloseCode.SessionInvalidated`, and obs-websocket requires that a client does not reconnect automatically after that, so the
client sets `AutoReconnect` to `false` and stays `Disconnected`. Connect again yourself when you want to. (Versions up to and including
4.0.0-beta1 reconnected anyway; that was fixed in 4.0.0-beta2.)

## Choosing the events

The `eventSubscription` argument of `ConnectAsync` selects the events that OBS Studio sends. To change the selection of a
connection that is open, call [`ReidentifyAsync`](xref:OBSStudioClient.ObsClient.ReidentifyAsync*). See
[Handling events](events.md#choosing-the-events-you-receive).

## Disconnecting

```csharp
client.Disconnect();   // closes the connection and switches AutoReconnect off
client.Dispose();      // does the same, and releases the client
```

`Disconnect()` also ends a connection that is still being opened (to an OBS Studio that does not complete the handshake, for example): the
attempt stops at once, `ConnectionState` is `Disconnected` a moment later, and the `ConnectAsync` that was waiting returns `false`.

## Logging

The constructor takes an optional `ILogger<ObsClient>`. At the debug level the client logs every message that it sends
(`Sending: …`) and receives (`Received: …`), which is the quickest way to see what goes over the wire. The answer to the
authentication challenge is left out of what is sent.

```csharp
using Microsoft.Extensions.Logging;

using var loggerFactory = LoggerFactory.Create(builder => builder
    .AddConsole()
    .SetMinimumLevel(LogLevel.Debug));

using var client = new ObsClient(loggerFactory.CreateLogger<ObsClient>());
```

(`LoggerFactory` is in the `Microsoft.Extensions.Logging` package, and `AddConsole` in `Microsoft.Extensions.Logging.Console`, which brings the
other one with it; the client itself only depends on `Microsoft.Extensions.Logging.Abstractions`, for the `ILogger` interface.) With
dependency injection, register the client and the container supplies the logger:

```csharp
builder.Services.AddSingleton<ObsClient>();
```

## Connecting to another machine

Use the host name or the IP address of the machine that runs OBS Studio, and make sure the port of the WebSocket server (4455 by
default) is open in the firewall of that machine.

```csharp
await client.ConnectAsync(
    password: "your-password", hostname: "streaming-pc.local", port: 4455);
```

There is no encryption between the client and OBS Studio, so connect across a network that you trust, or through a tunnel.

## How large a message can be

The client reads a message of OBS Studio into memory completely before it handles it, so what a server can make the client allocate has to
be bounded. [`ObsClient.MaxMessageSize`](xref:OBSStudioClient.ObsClient.MaxMessageSize) is the largest message that it accepts, in bytes. The default
is [`DefaultMaxMessageSize`](xref:OBSStudioClient.ObsClient.DefaultMaxMessageSize), 128 MiB: more than OBS Studio sends in nearly every case, but not in all of them.

A message that is larger makes the client close the connection with the close code `MessageTooBig` (1009), which
[`ConnectionClosed`](xref:OBSStudioClient.ObsClient.ConnectionClosed) reports. Nothing of the message is handled, the requests that were waiting for a response fail
as they do when any connection ends, and `AutoReconnect` connects again when it is on.

**Raise the limit before you ask for an answer that can be larger.** `GetSourceScreenshot` without an image width and height gives the image at the full resolution of the
source (with a width and a height, OBS Studio keeps each of them between 8 and 4096 pixels), so a very large source in a format that is not compressed can give more than the
default as base64. And OBS Studio answers a batch of requests with one message that holds all of its results, so several large answers in one batch add up. Such a legitimate
answer ends the connection like any other message that is too large, unless the limit is higher:

```csharp
client.MaxMessageSize = 512 * 1024 * 1024;
```

Lower the limit instead when you do not ask for such answers and connect to a server that you do not control:

```csharp
client.MaxMessageSize = 8 * 1024 * 1024;
```

The smallest value is 4096, and a change holds at once, also for the message that is being received.

## Threads

Requests can be sent from any thread, and at the same time: they take turns writing to the socket, and each response is matched
to its request. The events are raised by a dispatcher of the client, on a thread of the thread pool that is not the one that reads
from the socket; see [Handling events](events.md#rules-for-handlers).
