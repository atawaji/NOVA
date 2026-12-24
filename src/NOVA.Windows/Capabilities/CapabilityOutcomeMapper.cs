using NOVA.Contracts.Execution;
using NOVA.Contracts.Windows;

namespace NOVA.Windows.Capabilities;

/// <summary>Shared translation helpers from adapter outcomes to capability step results.</summary>
internal static class CapabilityOutcomeMapper
{
    public static CapabilityStepResult MapFailure(WindowsAdapterOutcome outcome, string fallbackCode)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var code = string.IsNullOrWhiteSpace(outcome.ErrorCode) ? fallbackCode : outcome.ErrorCode;
        var message = SanitizeMessage(outcome.Message);
        return outcome.Status switch
        {
            WindowsAdapterStatus.OutcomeUnknown => CapabilityStepResult.OutcomeUnknown(code, message),
            WindowsAdapterStatus.Cancelled => CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.Cancelled,
                string.IsNullOrWhiteSpace(message) ? "The operation was cancelled." : message),
            WindowsAdapterStatus.TimedOut => CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.TimedOut,
                string.IsNullOrWhiteSpace(message) ? "The operation timed out." : message),
            WindowsAdapterStatus.Unsupported => CapabilityStepResult.Failed(
                string.IsNullOrWhiteSpace(code) ? WindowsAdapterErrorCodes.NotSupported : code,
                string.IsNullOrWhiteSpace(message) ? "The operation is not supported on this host." : message),
            _ => CapabilityStepResult.Failed(
                string.IsNullOrWhiteSpace(code) ? fallbackCode : code,
                string.IsNullOrWhiteSpace(message) ? "The operation failed." : message)
        };
    }

    public static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        var characters = new List<char>(
            Math.Min(message.Length, WindowsIntegrationContract.MaxSafeMessageLength));
        foreach (var character in message)
        {
            if (characters.Count >= WindowsIntegrationContract.MaxSafeMessageLength)
            {
                break;
            }

            characters.Add(char.IsControl(character) ? ' ' : character);
        }

        return new string(characters.ToArray()).Trim();
    }
}
