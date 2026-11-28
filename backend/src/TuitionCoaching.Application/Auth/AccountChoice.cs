namespace TuitionCoaching.Application.Auth;

public record AccountChoice(Guid OrganizationId, string Institution, string Role);

public record LinkExternalRequest(string IdToken);