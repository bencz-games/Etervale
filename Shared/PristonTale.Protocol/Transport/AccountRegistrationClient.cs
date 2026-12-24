using System.Buffers.Binary;
using PristonTale.Contracts.Sessions;
using PristonTale.Protocol.Binary;
using PristonTale.Protocol.Packets;

namespace PristonTale.Protocol.Transport;

// A separate, short-lived connection. TLS must finish and the game server must greet us before any credentials are sent.
public static class AccountRegistrationClient
{
    public static Task ProbeAsync(string endpoint, CancellationToken ct = default) => ExchangeAsync(endpoint, null, ct);

    public static async Task<LoginFailure> RegisterAsync(string endpoint, string account, string password, CancellationToken ct = default)
    {
        return await ExchangeAsync(endpoint, new LoginPacket(ProtocolVersion.Current, account, password, "en"), ct);
    }

    private static async Task<LoginFailure> ExchangeAsync(string endpoint, LoginPacket? registration, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var uri = TlsTransport.ParseAddress(endpoint);
        var policy = ServerCertificatePolicy.FromAddress(uri);
        await using var connection = await TlsTransport.ConnectAsync(uri.Host, uri.Port, policy, deadline.Token);
        var reply = new TaskCompletionSource<LoginFailure>(TaskCreationOptions.RunContinuationsAsynchronously);
        var greeted = false;
        var run = connection.RunAsync(packet =>
        {
            try
            {
                var code = BinaryPrimitives.ReadUInt32LittleEndian(packet.Span[4..]);
                if (code == EtervaleOpcodes.ServerHello && !greeted)
                {
                    greeted = true;
                    var hello = ServerHelloPacket.Read(packet.Span);
                    if (hello.MinimumProtocol > ProtocolVersion.Current || hello.Protocol < ProtocolVersion.Minimum)
                    {
                        throw new InvalidDataException("Incompatible game protocol.");
                    }

                    if (registration is not { } request)
                    {
                        reply.TrySetResult(LoginFailure.None);
                    }
                    else
                    {
                        var buffer = new byte[LoginPacket.MaxSize];
                        var length = request.Write(buffer);
                        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), EtervaleOpcodes.RegisterAccount);
                        try
                        {
                            if (!connection.Send(buffer.AsSpan(0, length)))
                            {
                                throw new IOException("Connection closed.");
                            }
                        }
                        finally
                        {
                            Array.Clear(buffer);
                        }
                    }
                }
                else if (greeted && registration.HasValue && code == EtervaleOpcodes.LoginResult)
                {
                    reply.TrySetResult(LoginResultPacket.Read(packet.Span).Status);
                }
            }
            catch (Exception ex)
            {
                reply.TrySetException(ex);
            }
            return ValueTask.CompletedTask;
        }, deadline.Token);
        try
        {
            var winner = await Task.WhenAny(reply.Task, run).WaitAsync(deadline.Token);
            if (winner == run && !reply.Task.IsCompleted)
            {
                throw new IOException("Server closed the connection or does not support registration.");
            }
            return await reply.Task.WaitAsync(deadline.Token);
        }
        finally
        {
            connection.Close("account operation finished");
            await run;
        }
    }
}
