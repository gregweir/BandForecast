using System.Buffers;
using BandForecast.Core;
using MQTTnet;

namespace BandForecast;

internal sealed class Ft8Feed(Ft8Area area,ProfileStore store)
{
    private volatile Ft8Window? active;
    private volatile bool retrying;
    public Ft8Window? Current=>active;
    public bool Retrying=>retrying;
    public volatile string Waiting="Connecting…";

    public async Task Listen(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var lease=store.AcquireFt8();
                Waiting="Connecting…";
                await Connect(stop);
                return;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                Waiting="FT8 paused. Close other BandForecast windows or check access to your settings folder.";
                await Task.Delay(TimeSpan.FromSeconds(10),stop);
            }
        }
    }

    private async Task Connect(CancellationToken stop)
    {
        int delay=5;
        var factory=new MqttClientFactory();
        await Task.Delay(Random.Shared.Next(200,2001),stop);
        // Keep the ID for retries only. It carries no profile information.
        var clientId="BandForecast-"+Guid.NewGuid().ToString("N")[..10];
        while(!stop.IsCancellationRequested)
        {
            var start=Environment.TickCount64;
            try
            {
                using var client=factory.CreateMqttClient();
                var window=new Ft8Window(area);
                var disconnected=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                client.DisconnectedAsync+=_=>{disconnected.TrySetResult();return Task.CompletedTask;};
                client.ApplicationMessageReceivedAsync+=e=>{
                    var msg=e.ApplicationMessage;
                    if(!msg.Retain && msg.Payload.Length<=4096)
                        window.Add(msg.Payload.ToArray(),DateTimeOffset.UtcNow);
                    return Task.CompletedTask;
                };
                var options=new MqttClientOptionsBuilder()
                    .WithClientId(clientId)
                    .WithTcpServer("mqtt.pskreporter.info",1884)
                    .WithTlsOptions(t=>t.UseTls())
                    .WithCleanSession().WithKeepAlivePeriod(TimeSpan.FromSeconds(60)).Build();
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var result=await client.ConnectAsync(options,timeout.Token);
                if(result.ResultCode!=MqttClientConnectResultCode.Success)throw new IOException();
                var sub=await client.SubscribeAsync(factory.CreateSubscribeOptionsBuilder()
                    .WithTopicFilter(f=>f.WithTopic(area.Topic)).Build(),timeout.Token);
                if(sub.Items.Count!=1 || sub.Items.Any(x=>(int)x.ResultCode>=128))throw new IOException();
                retrying=false;
                active=window;
                await disconnected.Task.WaitAsync(stop);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception){ /* Network or broker unavailable. Never switch to plaintext. */ }
            finally { active=null; }
            retrying=true;
            if(Environment.TickCount64-start>120000)delay=5;
            try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(delay,Math.Min(120,delay+delay/2)+1)),stop); }
            catch(OperationCanceledException){return;}
            delay=Math.Min(90,delay*2);
        }
    }
}
