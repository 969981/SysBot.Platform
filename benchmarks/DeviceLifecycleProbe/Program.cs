using SysBot.ACNH.Adapter;
if(args.Length!=3)return 2;
var coordinator=new DeviceLifecycleCoordinator(args[0]);
try{
    using var lease=coordinator.Open("physical-switch-1",args[1]);
    Console.WriteLine("LOCKED");Console.Out.Flush();
    if(args[2]=="hold")Console.ReadLine();
    return 0;
}catch(IOException){Console.WriteLine("BUSY");return 3;}
catch(InvalidOperationException){Console.WriteLine("RESERVED");return 4;}
