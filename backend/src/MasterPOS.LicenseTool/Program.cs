using MasterPOS.Licensing;

namespace MasterPOS.LicenseTool;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            switch (args[0].ToLowerInvariant())
            {
                case "--genkeys":
                    return GenKeys(GetArg(args, "--out", "."));
                case "--fingerprint":
                    Console.WriteLine(MachineFingerprint.Compute());
                    return 0;
                case "--issue":
                    return Issue(args);
                default:
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static int GenKeys(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var (publicB64, privatePem) = LicenseSigner.GenerateKeyPair();
        var publicPath = Path.Combine(outDir, "public.b64");
        var privatePath = Path.Combine(outDir, "private.pem");
        File.WriteAllText(publicPath, publicB64);
        File.WriteAllText(privatePath, privatePem);
        Console.WriteLine($"public  key : {publicPath}");
        Console.WriteLine($"private key : {privatePath}  (keep safe, never ship to a client)");
        Console.WriteLine();
        Console.WriteLine($"Put this value into appsettings.json under License:PublicKey :");
        Console.WriteLine($"{publicB64}");
        return 0;
    }

    private static int Issue(string[] args)
    {
        var keyPath = RequiredArg(args, "--key");
        var serial = RequiredArg(args, "--serial");
        var company = RequiredArg(args, "--company");
        var fingerprint = RequiredArg(args, "--fingerprint");
        var outPath = GetArg(args, "--out", Path.Combine(Environment.CurrentDirectory, "license.dat"));

        var privatePem = File.ReadAllText(keyPath);
        var issuedAt = DateTimeOffset.UtcNow;
        DateTimeOffset expiresAt;
        var expiresArg = GetArg(args, "--expires", "");
        var daysArg = GetArg(args, "--days", "");
        if (!string.IsNullOrWhiteSpace(expiresArg) &&
            DateTimeOffset.TryParse(expiresArg, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
        {
            expiresAt = parsed.Date.ToUniversalTime().AddDays(1).AddTicks(-1);
        }
        else if (int.TryParse(daysArg, out var days) && days > 0)
        {
            expiresAt = issuedAt.Date.AddDays(days).AddTicks(-1);
        }
        else
        {
            Console.Error.WriteLine("Provide either --expires yyyy-MM-dd or --days <N> (days from today).");
            return 1;
        }

        var data = new LicenseData
        {
            Serial = serial,
            LicensedTo = company,
            MachineHash = fingerprint.Trim().ToLowerInvariant(),
            IssuedAt = issuedAt,
            ExpiresAt = expiresAt,
        };
        var signature = LicenseSigner.Sign(data, privatePem);
        var file = new LicenseFile
        {
            Serial = data.Serial,
            LicensedTo = data.LicensedTo,
            MachineHash = data.MachineHash,
            IssuedAt = data.IssuedAt,
            ExpiresAt = data.ExpiresAt,
            Signature = signature,
        };
        File.WriteAllText(outPath, file.ToJson());
        Console.WriteLine($"wrote {outPath}");
        Console.WriteLine($"serial     : {data.Serial}");
        Console.WriteLine($"licensedTo : {data.LicensedTo}");
        Console.WriteLine($"issuedAt   : {data.IssuedAt:o}");
        Console.WriteLine($"expiresAt  : {data.ExpiresAt:o}");
        return 0;
    }

    private static string RequiredArg(string[] args, string name)
    {
        var value = GetArg(args, name, "");
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"Missing required argument {name}.");
        return value;
    }

    private static string GetArg(string[] args, string name, string fallback)
    {
        var index = Array.IndexOf(args, name);
        if (index >= 0 && index + 1 < args.Length)
            return args[index + 1];
        return fallback;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("MasterPOS.LicenseTool");
        Console.WriteLine();
        Console.WriteLine("  --genkeys --out <dir>          Generate a keypair (public.b64 + private.pem).");
        Console.WriteLine("  --fingerprint                  Print this machine's license fingerprint.");
        Console.WriteLine("  --issue                        Sign a license file:");
        Console.WriteLine("      --key <private.pem>        Private key produced by --genkeys.");
        Console.WriteLine("      --serial <serial>          e.g. MPOS-2026-0001");
        Console.WriteLine("      --company <name>           Licensed company / site name.");
        Console.WriteLine("      --fingerprint <hex>        Machine fingerprint from --fingerprint on the client.");
        Console.WriteLine("      --days <N>                 Valid for N days from today.");
        Console.WriteLine("      [--expires yyyy-MM-dd]     OR an explicit expiry date (end of that day).");
        Console.WriteLine("      [--out <path>]             Output license.dat path (default: .\\license.dat).");
    }
}