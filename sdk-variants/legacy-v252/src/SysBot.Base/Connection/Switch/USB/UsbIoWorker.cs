using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SysBot.Base;

/// <summary>Opt-in bounded single-thread executor. Idle thread exits after five
/// seconds; no concurrent endpoint operations. Active driver calls may block.</summary>
internal sealed class UsbIoWorker
{
    private const int Capacity=16;
    private readonly object sync=new();
    private readonly Queue<Action> queue=new();
    private Thread? thread;
    private int outstanding;
    public Task<T> Submit<T>(Func<T> action,CancellationToken token)
    {
        if(token.IsCancellationRequested)return Task.FromCanceled<T>(token);
        lock(sync){
            if(outstanding>=Capacity)return Task.FromException<T>(new InvalidOperationException("USB I/O queue full (16 outstanding)."));
            var result=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.Enqueue(()=>{
                try{token.ThrowIfCancellationRequested();result.TrySetResult(action());}
                catch(OperationCanceledException) when(token.IsCancellationRequested){result.TrySetCanceled(token);}
                catch(Exception ex){result.TrySetException(ex);}
            });
            outstanding++;
            if(thread==null){
                thread=new Thread(Run){IsBackground=true,Name="SysBot USB I/O"};
                try{thread.Start();}
                catch(Exception ex){thread=null;queue.Dequeue();outstanding--;result.TrySetException(ex);}
            }
            Monitor.Pulse(sync);
            return result.Task;
        }
    }
    private void Run()
    {
        while(true){
            Action job;
            lock(sync){
                while(queue.Count==0){
                    if(!Monitor.Wait(sync,TimeSpan.FromSeconds(5))&&queue.Count==0){thread=null;return;}
                }
                job=queue.Dequeue();
            }
            try{job();}
            finally{lock(sync)outstanding--;}
        }
    }
}
