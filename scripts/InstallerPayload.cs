using System;
using System.IO;
using System.Runtime.InteropServices;

public static class CodexInstallerPayload
{
    // Inno Setup's SetupLdrOffsetTableResID and RT_RCDATA. Mapping as a
    // data/image resource does not run the installer or resolve its imports.
    private const int OffsetTableResource = 11111;
    private const int RawDataResource = 10;
    private const uint LoadAsResource = 0x00000022;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr FindResourceW(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LockResource(IntPtr resourceData);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool FreeLibrary(IntPtr module);

    public static long ReadDeclaredLength(string path)
    {
        var module = LoadLibraryExW(Path.GetFullPath(path), IntPtr.Zero, LoadAsResource);
        if (module == IntPtr.Zero)
            throw new InvalidDataException("Inno-Setup-Daten konnten nicht gelesen werden.");

        try
        {
            var resource = FindResourceW(module, new IntPtr(OffsetTableResource), new IntPtr(RawDataResource));
            if (resource == IntPtr.Zero)
                throw InvalidTable();
            uint size = SizeofResource(module, resource);
            if (size != 44 && size != 64)
                throw InvalidTable();
            var loaded = LoadResource(module, resource);
            var data = loaded == IntPtr.Zero ? IntPtr.Zero : LockResource(loaded);
            if (data == IntPtr.Zero)
                throw InvalidTable();
            var bytes = new byte[(int)size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return DecodeDeclaredLength(bytes);
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    // Layout follows Inno Setup's public TSetupLdrOffsetTable, versions 1 and 2.
    public static long DecodeDeclaredLength(byte[] bytes)
    {
        byte[] id = { 0x72, 0x44, 0x6c, 0x50, 0x74, 0x53, 0xcd, 0xe6, 0xd7, 0x7b, 0x0b, 0x2a };
        if (bytes.Length != 44 && bytes.Length != 64)
            throw InvalidTable();
        for (int i = 0; i < id.Length; i++)
        {
            if (bytes[i] != id[i]) throw InvalidTable();
        }

        uint version = BitConverter.ToUInt32(bytes, 12);
        if ((bytes.Length == 44 ? version != 1 : version != 2) ||
            Crc32(bytes, bytes.Length - 4) != BitConverter.ToUInt32(bytes, bytes.Length - 4))
            throw InvalidTable();

        long length = version == 1 ? BitConverter.ToUInt32(bytes, 16) : BitConverter.ToInt64(bytes, 16);
        if (length <= 0) throw InvalidTable();
        return length;
    }

    private static uint Crc32(byte[] bytes, int count)
    {
        uint value = uint.MaxValue;
        for (int i = 0; i < count; i++)
        {
            value ^= bytes[i];
            for (int k = 0; k < 8; k++)
                value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
        }
        return ~value;
    }

    private static InvalidDataException InvalidTable()
    {
        return new InvalidDataException("Inno-Setup-Daten haben eine ungültige oder unbekannte Offset-Tabelle.");
    }
}
