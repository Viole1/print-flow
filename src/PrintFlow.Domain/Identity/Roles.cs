namespace PrintFlow.Domain.Identity;

public static class Roles
{
    public const string Customer = "Customer";
    public const string Operator = "Operator";

    public static readonly string[] All = [Customer, Operator];
}

