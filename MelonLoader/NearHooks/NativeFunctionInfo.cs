#if ANDROID && NET6_0_OR_GREATER
using System;
using System.Collections.Generic;

namespace MelonLoader.NearHooks;

/// <summary>Exact function bounds from the unwind table (.eh_frame_hdr) of the loaded image containing an address.</summary>
internal static unsafe class NativeFunctionInfo
{
    private const uint PT_GNU_EH_FRAME = 0x6474E550;

    // version 1, any .eh_frame pointer, udata4 count, sorted table of datarel sdata4 pairs
    private const byte UData4 = 0x03;
    private const byte DataRelSData4 = 0x3B;

    private static readonly Dictionary<nint, nint> s_UnwindHeaders = new();

    /// <summary>Size of the function starting at <paramref name="address"/>, or 0 if unknown.</summary>
    public static int GetSize(nint address) =>
        TryGetFunction(address, out var start, out var size) && start == address ? size : 0;

    /// <summary>Returns false if the bounds aren't known.</summary>
    public static bool TryGetFunction(nint address, out nint start, out int size)
    {
        start = 0;
        size = 0;

        nint header;
        try
        {
            var imageBase = NearMemory.ImageBase(address);
            lock (s_UnwindHeaders)
            {
                if (!s_UnwindHeaders.TryGetValue(imageBase, out header))
                    s_UnwindHeaders[imageBase] = header = FindUnwindHeader(imageBase);
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        return header != 0 && TryFind((byte*)header, address, out start, out size);
    }

    private static nint FindUnwindHeader(nint imageBase)
    {
        var elf = (byte*)imageBase;
        var phOff = *(ulong*)(elf + 0x20);
        var phEntSize = *(ushort*)(elf + 0x36);
        var phNum = *(ushort*)(elf + 0x38);

        ulong? firstLoad = null;
        ulong unwind = 0;
        for (var i = 0; i < phNum; i++)
        {
            var ph = elf + phOff + i * phEntSize;
            var type = *(uint*)ph;
            var vaddr = *(ulong*)(ph + 0x10);
            var align = *(ulong*)(ph + 0x30);
            if (type == 1)
                firstLoad ??= align > 1 ? vaddr & ~(align - 1) : vaddr;
            else if (type == PT_GNU_EH_FRAME)
                unwind = vaddr;
        }

        return firstLoad == null || unwind == 0 ? 0 : (nint)((ulong)imageBase - firstLoad.Value + unwind);
    }

    internal static bool TryFind(byte* header, nint address, out nint start, out int size)
    {
        start = 0;
        size = 0;
        if (header[0] != 1 || header[2] != UData4 || header[3] != DataRelSData4 || (header[1] & 0x0F) is not (0x03 or 0x0B))
            return false;

        var count = *(int*)(header + 8);
        var table = (int*)(header + 12);

        // Last entry that starts at or before the address
        int low = 0, high = count - 1, found = -1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            if ((nint)header + table[middle * 2] <= address)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (found < 0)
            return false;

        var entryStart = (nint)header + table[found * 2];
        var fde = header + table[found * 2 + 1];

        // FDE: length, CIE pointer, start, length. Anything but the usual pcrel sdata4 start won't match the table.
        var fdeStart = (nint)(fde + 8) + *(int*)(fde + 8);
        var fdeSize = *(int*)(fde + 12);
        if (fdeStart != entryStart || fdeSize <= 0 || address >= entryStart + fdeSize)
            return false;

        start = entryStart;
        size = fdeSize;
        return true;
    }
}
#endif
