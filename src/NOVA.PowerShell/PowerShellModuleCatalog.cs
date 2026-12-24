using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

internal sealed class RegisteredPowerShellModule
{
    public RegisteredPowerShellModule(
        ApprovedPowerShellModule descriptor,
        IReadOnlyDictionary<string, ApprovedPowerShellFunction> functions,
        string manifestPath,
        string scriptPath,
        string manifestSha256,
        string scriptSha256)
    {
        Descriptor = descriptor;
        Functions = functions;
        ManifestPath = manifestPath;
        ScriptPath = scriptPath;
        ManifestSha256 = manifestSha256;
        ScriptSha256 = scriptSha256;
    }

    public ApprovedPowerShellModule Descriptor { get; }
    public IReadOnlyDictionary<string, ApprovedPowerShellFunction> Functions { get; }
    public string ManifestPath { get; }
    public string ScriptPath { get; }
    public string ManifestSha256 { get; }
    public string ScriptSha256 { get; }

    public ApprovedPowerShellFunction? FindFunction(string functionId) =>
        Functions.TryGetValue(functionId, out var function) ? function : null;
}

internal static partial class PowerShellModuleCatalog
{
    private static readonly Regex ModuleIdPattern = CreateModuleIdPattern();
    private static readonly Regex VersionPattern = CreateVersionPattern();
    private static readonly Regex FunctionPattern = CreateFunctionPattern();
    private static readonly Regex IdentifierPattern = CreateIdentifierPattern();
    private static readonly Regex FileNamePattern = CreateFileNamePattern();
    private static readonly Regex Sha256Pattern = CreateSha256Pattern();
    private static readonly Regex ManifestForbiddenKeyPattern = CreateManifestForbiddenKeyPattern();
    private static readonly Regex[] ForbiddenScriptPatterns =
    [
        CreatePattern("\\bInvoke-Expression\\b"),
        CreatePattern("\\biex\\b"),
        CreatePattern("\\bInvoke-Command\\b"),
        CreatePattern("\\bStart-Process\\b"),
        CreatePattern("\\bStart-Job\\b"),
        CreatePattern("\\bStart-ThreadJob\\b"),
        CreatePattern("\\bInvoke-WebRequest\\b"),
        CreatePattern("\\bInvoke-RestMethod\\b"),
        CreatePattern("\\bTest-NetConnection\\b"),
        CreatePattern("\\bResolve-DnsName\\b"),
        CreatePattern("\\bcurl\\b"),
        CreatePattern("\\bwget\\b"),
        CreatePattern("\\bAdd-Type\\b"),
        CreatePattern("\\bNew-Object\\b"),
        CreatePattern("\\bOut-File\\b"),
        CreatePattern("\\bSet-Content\\b"),
        CreatePattern("\\bAdd-Content\\b"),
        CreatePattern("\\bClear-Content\\b"),
        CreatePattern("\\bRemove-Item\\b"),
        CreatePattern("\\bMove-Item\\b"),
        CreatePattern("\\bCopy-Item\\b"),
        CreatePattern("\\bRename-Item\\b"),
        CreatePattern("\\bNew-Item\\b"),
        CreatePattern("\\bSet-Item\\b"),
        CreatePattern("\\[scriptblock\\]\\s*::"),
        CreatePattern("\\[powershell\\]\\s*::"),
        CreatePattern("System\\.Diagnostics\\.Process"),
        CreatePattern("Diagnostics\\.Process"),
        CreatePattern("System\\.Net\\b"),
        CreatePattern("Net\\.WebClient"),
        CreatePattern("Net\\.Http"),
        CreatePattern("HttpClient"),
        CreatePattern("WebRequest"),
        CreatePattern("\\bSocket\\b"),
        CreatePattern("System\\.IO\\.File\\b"),
        CreatePattern("System\\.IO\\.Directory\\b"),
        CreatePattern("&\\s*\\(")
    ];

    public static IReadOnlyDictionary<string, RegisteredPowerShellModule> Build(
        IEnumerable<ApprovedPowerShellModule>? modules)
    {
        var registered = new Dictionary<string, RegisteredPowerShellModule>(StringComparer.Ordinal);
        if (modules is null)
        {
            return registered;
        }

        foreach (var descriptor in modules)
        {
            if (descriptor is null)
            {
                throw new PowerShellHostConfigurationException("Approved module entries must not be null.");
            }

            var moduleId = descriptor.ModuleId ?? string.Empty;
            if (!ModuleIdPattern.IsMatch(moduleId) ||
                moduleId.Length > PowerShellHostContract.MaxIdentifierLength)
            {
                throw new PowerShellHostConfigurationException("Approved module identifier is invalid.");
            }

            if (registered.ContainsKey(moduleId))
            {
                throw new PowerShellHostConfigurationException("Approved module identifiers must be unique.");
            }

            var moduleVersion = descriptor.ModuleVersion ?? string.Empty;
            if (!VersionPattern.IsMatch(moduleVersion))
            {
                throw new PowerShellHostConfigurationException("Approved module version must be a three-part numeric version.");
            }

            var manifestFileName = descriptor.ManifestFileName ?? string.Empty;
            var scriptFileName = descriptor.ScriptFileName ?? string.Empty;
            var manifestSha = ValidateSha256(descriptor.ManifestSha256, "manifest");
            var scriptSha = ValidateSha256(descriptor.ScriptSha256, "script");
            if (!FileNamePattern.IsMatch(manifestFileName) ||
                !FileNamePattern.IsMatch(scriptFileName))
            {
                throw new PowerShellHostConfigurationException("Approved module file names must be simple safe names.");
            }

            var directory = ValidateModuleDirectory(descriptor.ModuleDirectory);
            var normalizedDescriptor = descriptor with
            {
                ModuleId = moduleId,
                ModuleVersion = moduleVersion,
                ModuleDirectory = directory,
                ManifestFileName = manifestFileName,
                ScriptFileName = scriptFileName,
                Functions = descriptor.Functions
            };

            var manifestPath = Path.GetFullPath(Path.Combine(directory, manifestFileName));
            var scriptPath = Path.GetFullPath(Path.Combine(directory, scriptFileName));
            VerifyFileWithinDirectory(manifestPath, directory, "Approved module manifest");
            VerifyFileWithinDirectory(scriptPath, directory, "Approved module script");
            ValidateModuleFile(manifestPath, manifestSha, "manifest");
            ValidateModuleFile(scriptPath, scriptSha, "script");
            ValidateModuleDirectoryContents(directory, normalizedDescriptor);
            ValidateManifestPolicy(manifestPath, normalizedDescriptor);
            ValidateScriptPolicy(scriptPath);

            var functions = ValidateFunctions(normalizedDescriptor.Functions);
            registered.Add(
                moduleId,
                new RegisteredPowerShellModule(
                    normalizedDescriptor,
                    functions,
                    manifestPath,
                    scriptPath,
                    manifestSha,
                    scriptSha));
        }

        return registered;
    }

    public static bool VerifyIntegrity(RegisteredPowerShellModule module, out string errorCode)
    {
        try
        {
            var directory = ValidateModuleDirectory(module.Descriptor.ModuleDirectory);
            VerifyFileWithinDirectory(module.ManifestPath, directory, "Approved module manifest");
            VerifyFileWithinDirectory(module.ScriptPath, directory, "Approved module script");

            if (!string.Equals(ComputeSha256(module.ManifestPath), module.ManifestSha256, StringComparison.Ordinal) ||
                !string.Equals(ComputeSha256(module.ScriptPath), module.ScriptSha256, StringComparison.Ordinal))
            {
                errorCode = "module_integrity_mismatch";
                return false;
            }

            errorCode = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PowerShellHostConfigurationException)
        {
            errorCode = "module_unavailable";
            return false;
        }
    }

    public static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static IReadOnlyDictionary<string, ApprovedPowerShellFunction> ValidateFunctions(
        IReadOnlyList<ApprovedPowerShellFunction>? functions)
    {
        if (functions is null || functions.Count == 0 || functions.Count > PowerShellHostContract.MaxFunctions)
        {
            throw new PowerShellHostConfigurationException("Approved module must declare between 1 and 64 functions.");
        }

        var result = new Dictionary<string, ApprovedPowerShellFunction>(StringComparer.Ordinal);
        foreach (var function in functions)
        {
            if (function is null)
            {
                throw new PowerShellHostConfigurationException("Approved function identifier is invalid.");
            }

            var functionId = function.FunctionId ?? string.Empty;
            if (!FunctionPattern.IsMatch(functionId))
            {
                throw new PowerShellHostConfigurationException("Approved function identifier is invalid.");
            }

            if (result.ContainsKey(functionId))
            {
                throw new PowerShellHostConfigurationException("Approved function identifiers must be unique within a module.");
            }

            if (function.Parameters is null ||
                function.Parameters.Count > PowerShellHostContract.MaxParameters ||
                function.Outputs is null ||
                function.Outputs.Count == 0)
            {
                throw new PowerShellHostConfigurationException("Approved function parameter and output declarations are invalid.");
            }

            var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in function.Parameters)
            {
                if (parameter is null)
                {
                    throw new PowerShellHostConfigurationException("Approved function parameter name is invalid or duplicated.");
                }

                var parameterName = parameter.Name ?? string.Empty;
                if (!IdentifierPattern.IsMatch(parameterName) ||
                    !parameterNames.Add(parameterName))
                {
                    throw new PowerShellHostConfigurationException("Approved function parameter name is invalid or duplicated.");
                }

                if (parameter.Kind == PowerShellValueKind.String)
                {
                    if (parameter.MinimumStringLength < 0 ||
                        parameter.MaximumStringLength > PowerShellHostContract.MaxStringLength ||
                        parameter.MinimumStringLength > parameter.MaximumStringLength)
                    {
                        throw new PowerShellHostConfigurationException("Approved string parameter length bounds are invalid.");
                    }
                }
                else if (parameter.Kind == PowerShellValueKind.Integer)
                {
                    if (parameter.MinimumIntegerValue > parameter.MaximumIntegerValue)
                    {
                        throw new PowerShellHostConfigurationException("Approved integer parameter bounds are invalid.");
                    }
                }
            }

            var outputNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var output in function.Outputs)
            {
                if (output is null)
                {
                    throw new PowerShellHostConfigurationException("Approved output field name is invalid or duplicated.");
                }

                var outputName = output.Name ?? string.Empty;
                if (!IdentifierPattern.IsMatch(outputName) ||
                    !outputNames.Add(outputName))
                {
                    throw new PowerShellHostConfigurationException("Approved output field name is invalid or duplicated.");
                }

                if (output.Kind == PowerShellValueKind.String &&
                    (output.MaximumStringLength < 0 ||
                     output.MaximumStringLength > PowerShellHostContract.MaxStringLength))
                {
                    throw new PowerShellHostConfigurationException("Approved string output length bound is invalid.");
                }
            }

            result.Add(functionId, function);
        }

        return result;
    }

    private static string ValidateModuleDirectory(string? moduleDirectory)
    {
        if (string.IsNullOrWhiteSpace(moduleDirectory) || !Path.IsPathFullyQualified(moduleDirectory))
        {
            throw new PowerShellHostConfigurationException("Approved module directory must be an absolute path.");
        }

        var fullPath = Path.GetFullPath(moduleDirectory);
        if (!Directory.Exists(fullPath))
        {
            throw new PowerShellHostConfigurationException("Approved module directory does not exist.");
        }

        var attributes = File.GetAttributes(fullPath);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new PowerShellHostConfigurationException("Approved module directory must not be a reparse point.");
        }

        return fullPath;
    }

    private static void VerifyFileWithinDirectory(string filePath, string directory, string label)
    {
        var normalizedDirectory = directory.EndsWith(Path.DirectorySeparatorChar)
            ? directory
            : directory + Path.DirectorySeparatorChar;
        if (!filePath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(filePath), directory, StringComparison.OrdinalIgnoreCase))
        {
            throw new PowerShellHostConfigurationException($"{label} resolves outside the approved module directory.");
        }
    }

    private static void ValidateModuleFile(string path, string expectedSha256, string label)
    {
        if (!File.Exists(path))
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} file does not exist.");
        }

        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} must not be a reparse point.");
        }

        var length = new FileInfo(path).Length;
        if (length <= 0 || length > PowerShellHostContract.MaxModuleFileBytes)
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} size is outside allowed bounds.");
        }

        if (!string.Equals(ComputeSha256(path), expectedSha256, StringComparison.Ordinal))
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} SHA-256 does not match the approved descriptor.");
        }
    }

    private static void ValidateModuleDirectoryContents(string directory, ApprovedPowerShellModule descriptor)
    {
        var entries = Directory.EnumerateFileSystemEntries(directory).ToArray();
        if (entries.Length != 2)
        {
            throw new PowerShellHostConfigurationException("Approved module directory must contain only its manifest and root script.");
        }

        foreach (var entry in entries)
        {
            var name = Path.GetFileName(entry);
            if (!string.Equals(name, descriptor.ManifestFileName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(name, descriptor.ScriptFileName, StringComparison.OrdinalIgnoreCase))
            {
                throw new PowerShellHostConfigurationException("Approved module directory contains an unapproved file.");
            }
        }
    }

    private static void ValidateManifestPolicy(string manifestPath, ApprovedPowerShellModule descriptor)
    {
        var text = ReadPolicyText(manifestPath, "manifest");
        if (ManifestForbiddenKeyPattern.IsMatch(text))
        {
            throw new PowerShellHostConfigurationException("Approved module manifest contains a blocked loading directive.");
        }

        if (!Regex.IsMatch(text, "RootModule\\s*=\\s*['\"]" + Regex.Escape(descriptor.ScriptFileName) + "['\"]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            throw new PowerShellHostConfigurationException("Approved module manifest must declare the approved root script.");
        }
    }

    private static void ValidateScriptPolicy(string scriptPath)
    {
        var text = ReadPolicyText(scriptPath, "script");
        foreach (var pattern in ForbiddenScriptPatterns)
        {
            if (pattern.IsMatch(text))
            {
                throw new PowerShellHostConfigurationException("Approved module script violates the PowerShell host execution policy.");
            }
        }
    }

    private static string ReadPolicyText(string path, string label)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            if (text.Length == 0 || text.Length > PowerShellHostContract.MaxModuleFileBytes)
            {
                throw new PowerShellHostConfigurationException($"Approved module {label} size is outside allowed bounds.");
            }

            return text;
        }
        catch (DecoderFallbackException)
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} must be valid UTF-8 text.");
        }
    }

    private static string ValidateSha256(string? value, string label)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (!Sha256Pattern.IsMatch(normalized))
        {
            throw new PowerShellHostConfigurationException($"Approved module {label} SHA-256 must be 64 hexadecimal characters.");
        }

        return normalized;
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(\\.[a-z0-9][a-z0-9-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateModuleIdPattern();

    [GeneratedRegex("^[0-9]{1,5}\\.[0-9]{1,5}\\.[0-9]{1,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateVersionPattern();

    [GeneratedRegex("^[A-Za-z]{1,32}-[A-Za-z][A-Za-z0-9]{0,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateFunctionPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateIdentifierPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateFileNamePattern();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateSha256Pattern();

    [GeneratedRegex("\\b(ScriptsToProcess|NestedModules|RequiredModules|ModuleToProcess)\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateManifestForbiddenKeyPattern();

    private static Regex CreatePattern(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}




