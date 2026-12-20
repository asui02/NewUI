using System.Runtime.InteropServices;

namespace NewUI;

// Keep Windows shortcuts native. Only a standalone Win release invokes NewUI.
internal sealed class StartShortcut : IDisposable
{
    internal const ushort MenuKey=0xE8; // unassigned virtual key
    delegate nint KeyboardProc(int code,nint message,nint data);
    [DllImport("user32.dll")] static extern nint SetWindowsHookExW(int id,KeyboardProc callback,nint module,uint thread);
    [DllImport("kernel32.dll")] static extern nint GetModuleHandleW(nint name);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook,int code,nint message,nint data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public Payload Data;
        public Input(ushort key,uint flags)
        {
            Type=1;
            Data=new Payload{Key=key,Flags=flags};
        }
    }
    // Reserve the entire native INPUT union, including the larger mouse variant.
    [StructLayout(LayoutKind.Explicit)]
    struct Payload
    {
        [FieldOffset(0)] public ushort Key;
        [FieldOffset(4)] public uint Flags;
        [FieldOffset(16)] public MouseTail Tail;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MouseTail { public uint Time; public nint ExtraInfo; }
    readonly KeyboardProc callback;
    readonly nint hook;
    int pending;
    public bool Active=>hook!=0;

    public StartShortcut()
    {
        callback=OnKey;
        hook=SetWindowsHookExW(13,callback,GetModuleHandleW(0),0);
    }

    nint OnKey(int code,nint message,nint data)
    {
        if(code==0)
        {
            int key=Marshal.ReadInt32(data);
            bool down=message is 0x100 or 0x104;
            if(key is not (0x5B or 0x5C))
            {
                if(down) pending=0;
            }
            else if(down)
            {
                if(GetAsyncKeyState(key)>=0)
                    pending=GetAsyncKeyState(16)<0 || GetAsyncKeyState(17)<0 || GetAsyncKeyState(18)<0 ? 0 : key;
            }
            else if(pending==key)
            {
                pending=0;
                // Route the tap through our registered hotkey. WM_HOTKEY
                // grants foreground activation for the menu without stealing focus.
                Input[] release=[new(MenuKey,0),new(MenuKey,2),new((ushort)key,3)];
                if(SendInput(3,release,Marshal.SizeOf<Input>())==3)
                {
                    return 1;
                }
            }
        }
        return CallNextHookEx(hook,code,message,data);
    }
    public void Dispose()
    {
        if(hook!=0) UnhookWindowsHookEx(hook);
    }
}
