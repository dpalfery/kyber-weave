namespace KyberDash.Data.Repositories;

/// <summary>Codes of the refusals the store raises when a value breaks a rule its schema enforces.</summary>
public static class StoreErrorCodes
{
    /// <summary>Error code raised when a relational or domain constraint invariant is violated.</summary>
    public const string ConstraintViolatedCode = "STORE_CONSTRAINT_VIOLATED";

    /// <summary>Error code raised when standalone JSON object or array text is passed for a plain-text column.</summary>
    public const string JsonTextRefusedCode = "STORE_JSON_TEXT_REFUSED";
}
