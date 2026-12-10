// Signs a Setup exe so that installed copies of Pluck accept it as an update.
//
//   dotnet run scripts/sign-update.cs -- <file>      writes <file>.sig
//   dotnet run scripts/sign-update.cs -- --new-key   makes the key once and prints its public half
//
// The private key stays outside the repository. Back it up: without it, installed copies cannot be updated.
using System.Security.Cryptography;

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pluck");
var keyFile = Path.Combine(folder, "update-key.pem");

if (args is ["--new-key"])
{
    if (File.Exists(keyFile)) return Fail($"There is already a key at {keyFile}.");
    using var fresh = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Directory.CreateDirectory(folder);
    File.WriteAllText(keyFile, fresh.ExportPkcs8PrivateKeyPem());
    Console.WriteLine($"Private key written to {keyFile}");
    Console.WriteLine("Public key, for src/Pluck/Updates/Updater.cs:");
    Console.WriteLine(fresh.ExportSubjectPublicKeyInfoPem());
    return 0;
}

if (args is not [var file] || !File.Exists(file)) return Fail("Give the file to sign.");
if (!File.Exists(keyFile)) return Fail($"No signing key at {keyFile}.");

using var key = ECDsa.Create();
key.ImportFromPem(File.ReadAllText(keyFile));
using var stream = File.OpenRead(file);
File.WriteAllBytes(file + ".sig", key.SignData(stream, HashAlgorithmName.SHA256));
Console.WriteLine($"Signed {file}.sig");
return 0;

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
