using System;
using System.Drawing;
using RemoteInputPrivacy;

// Pure mode-array tests. No calls to apply a display configuration.
internal static class DisplayModes
{
    static void Set(byte[] array, int offset, int value)
    {
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, array, offset, 4);
    }

    static void Require(bool value, string why)
    {
        if (!value) throw new Exception(why);
    }

    static void Main()
    {
        // Primary desktop 2560x1600 and an 800x600 virtual desktop off to the left.
        var paths = new byte[144];
        var modes = new byte[192];
        Set(paths, 12, 1);
        Set(paths, 72 + 12, 0);
        Set(paths, 72 + 32, 2);
        Set(paths, 72 + 48, 60);
        Set(paths, 72 + 52, 1);
        Set(paths, 72 + 56, 1);
        Set(modes, 0, 1);
        Set(modes, 4, 17);
        Set(modes, 16, 800);
        Set(modes, 20, 600);
        Set(modes, 24, 4);
        Set(modes, 28, -800);
        Set(modes, 64, 1);
        Set(modes, 80, 2560);
        Set(modes, 84, 1600);
        Set(modes, 128, 2);
        Set(modes, 132, 31);
        var wanted = VirtualOutput.PrimarySize(paths, 2, modes, 3);
        Require(wanted == new Size(2560,1600), "primary pixels");
        var available = new[] { new Size(800,600), new Size(1920,1080), new Size(2560,1440),
            new Size(2560,1440), Size.Empty, wanted, new Size(3840,2160) };
        var ordered = new System.Collections.Generic.List<Size>(VirtualOutput.Candidates(wanted, available));
        Require(ordered.Count == 5 && ordered[0] == wanted && ordered[1] == new Size(2560,1440), "nearest virtual mode");
        var alternate = new byte[72];
        Buffer.BlockCopy(paths, 72, alternate, 0, 72);
        var selected = VirtualOutput.BuildModes(alternate, modes, 3, ordered[1], false);
        Require(VirtualOutput.PrimarySize(alternate, 1, selected, 1) == ordered[1], "fallback size");
        Require(VirtualOutput.PrimarySize(paths, 2, modes, 3) == wanted, "primary unchanged");
        foreach (bool keepSignal in new[]{false, true})
        {
            var path = new byte[72];
            Buffer.BlockCopy(paths, 72, path, 0, 72);
            var result = VirtualOutput.BuildModes(path, modes, 3, wanted, keepSignal);
            Require(VirtualOutput.PrimarySize(path, 1, result, (uint)(result.Length / 64)) == wanted, "output size and origin");
            Require(BitConverter.ToInt32(result, 4) == 17 && BitConverter.ToInt32(result, 24) == 4, "source identity and pixel format");
            Require(BitConverter.ToInt32(path, 12) == 0, "source index");
            if (keepSignal)
                Require(BitConverter.ToInt32(path, 32) == 1 && BitConverter.ToInt32(result, 68) == 31, "signal remap");
            else
                Require(BitConverter.ToInt32(path, 32) == -1 && BitConverter.ToInt64(path, 48) == 0 &&
                        BitConverter.ToInt32(path, 56) == 0, "unconstrained signal timing");
        }
        Require(BitConverter.ToInt32(modes, 16) == 800 && BitConverter.ToInt32(modes, 28) == -800, "original layout must be restorable");
        // A cloned desktop has both paths pointing to the same mode.
        Set(paths, 72 + 12, 1);
        Require(VirtualOutput.PrimarySize(paths, 2, modes, 3) == wanted, "clone source");
        Set(paths, 12, -1);
        try { VirtualOutput.PrimarySize(paths, 2, modes, 3); throw new Exception("missing source accepted"); }
        catch (InvalidOperationException) { }
        Console.WriteLine("Display mode checks passed");
    }
}
