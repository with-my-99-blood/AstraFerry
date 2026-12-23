using System;
using System.IO;
internal static class VerifyServicePayload {
    static int Main(string[] args) {
        try { RemoteInputService.Program.VerifyPayload(args[0]); return 0; }
        catch (InvalidDataException) { return 2; }
        catch (FileNotFoundException) { return 2; }
    }
}
