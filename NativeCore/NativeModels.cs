internal sealed class DetectionInfo
{
    public string AppKind = string.Empty;
    public string ExecutionKind = string.Empty;
    public string Confidence = string.Empty;
    public string RiskLevel = string.Empty;
    public string RecommendedActions = string.Empty;
    public string DisabledActions = string.Empty;
    public string MechanismRule = string.Empty;
    public string MechanismStableStrategy = string.Empty;
    public string MechanismDisabledReason = string.Empty;
    public string MechanismRollback = string.Empty;
    public string MechanismUpdateRisk = string.Empty;
    public string ResolvedExe = string.Empty;
    public string Reason = string.Empty;
    public string BackupRoot = string.Empty;
    public string SignatureStatus = string.Empty;
    public string SignerSubject = string.Empty;
    public string SignatureStatusCode = string.Empty;
    public string OperationRisk = string.Empty;
    public string ExpectedSignatureImpact = string.Empty;

    public bool HasRecommendedAction(string action)
    {
        return ContainsAction(RecommendedActions, action);
    }

    public bool HasDisabledAction(string action)
    {
        return ContainsAction(DisabledActions, action);
    }

    private static bool ContainsAction(string values, string action)
    {
        if (string.IsNullOrWhiteSpace(values) || string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        string[] parts = values.Split(',');
        foreach (string part in parts)
        {
            if (string.Equals(part.Trim(), action, System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

internal sealed class NativeInputValidationException : System.Exception
{
    public NativeInputValidationException(string message)
        : base(message)
    {
    }
}

internal sealed class NativeUnsupportedTargetException : System.InvalidOperationException
{
    public NativeUnsupportedTargetException(string message)
        : base(message)
    {
    }
}
