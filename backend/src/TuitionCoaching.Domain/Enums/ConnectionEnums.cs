namespace TuitionCoaching.Domain.Enums;

public enum ConnectionKind
{
    // A student account is connected to a student record
    Student = 1,

    // A guardian account is connected to a student record
    Guardian = 2
}

public enum ConnectionStatus
{
    Pending = 1,
    Accepted = 2,
    Declined = 3,
    Revoked = 4
}