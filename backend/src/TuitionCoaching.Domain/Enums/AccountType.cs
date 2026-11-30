namespace TuitionCoaching.Domain.Enums;

// The role a person chooses after registering. It decides what they can do next.
public enum AccountType
{
    Student = 1,
    Guardian = 2,
    Teacher = 3,
    CoachingOwner = 4
}