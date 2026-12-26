using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace CodexDock
{
    internal sealed class RuntimeMonitor : IDisposable
    {
        private delegate void WindowEvent(IntPtr hook,uint type,IntPtr window,int objectId,int childId,uint thread,uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,WindowEvent callback,uint process,uint thread,uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        private readonly WindowEvent callback;
        private readonly IntPtr windowHook;
        private ManagementEventWatcher starts;
        private ManagementEventWatcher stops;
        private readonly object gate=new object();
        private HashSet<int> known=new HashSet<int>();
        private int dirty=1;
        private volatile bool disposed;
        public bool ProcessEventsAvailable {get;private set;}
        public string ProcessEventDiagnostic {get;private set;}
        public bool WindowEventsAvailable {get{return windowHook!=IntPtr.Zero;}}
        public event Action<int,bool> ProcessObserved;

        public RuntimeMonitor()
        {
            callback=OnWindow;
            windowHook=SetWinEventHook(0x8001,0x800C,IntPtr.Zero,callback,0,0,0);
            try
            {
                starts=new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace WHERE ProcessName='ChatGPT.exe'"));
                stops=new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_ProcessStopTrace WHERE ProcessName='ChatGPT.exe'"));
                starts.EventArrived+=(s,e)=>OnProcess(e,true); stops.EventArrived+=(s,e)=>OnProcess(e,false);
                starts.Stopped+=OnStopped; stops.Stopped+=OnStopped;
                starts.Start(); stops.Start(); ProcessEventsAvailable=true;
            }
            catch(Exception error)
            {
                ProcessEventDiagnostic=error.GetType().Name+": "+error.Message;
                if(starts!=null) {starts.Dispose();starts=null;}
                if(stops!=null) {stops.Dispose();stops=null;}
                ProcessEventsAvailable=false;
            }
        }
        public void Track(IEnumerable<int> pids) {lock(gate) known=new HashSet<int>(pids);}
        public bool ConsumeDirty() {return Interlocked.Exchange(ref dirty,0)!=0;}
        private void OnProcess(EventArrivedEventArgs value,bool started)
        {
            if(disposed) return; MarkDirty();
            var observer=ProcessObserved;
            if(observer!=null) observer(Convert.ToInt32(value.NewEvent["ProcessID"]),started);
        }
        private void OnStopped(object sender,StoppedEventArgs value)
        {
            if(disposed) return; ProcessEventsAvailable=false; ProcessEventDiagnostic=value.Status.ToString(); MarkDirty();
        }
        private void MarkDirty() {if(!disposed) Interlocked.Exchange(ref dirty,1);}
        private void OnWindow(IntPtr hook,uint type,IntPtr window,int objectId,int childId,uint thread,uint time)
        {
            if(disposed || objectId!=0 || childId!=0 || window==IntPtr.Zero) return;
            uint owner; GetWindowThreadProcessId(window,out owner);
            lock(gate) if(known.Contains((int)owner)) MarkDirty();
        }
        public void Dispose()
        {
            disposed=true;
            if(windowHook!=IntPtr.Zero) UnhookWinEvent(windowHook);
            if(starts!=null) {try {starts.Stop();} catch {} finally {starts.Dispose();}}
            if(stops!=null) {try {stops.Stop();} catch {} finally {stops.Dispose();}}
            GC.KeepAlive(callback);
        }
    }
}
