// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal;

internal sealed class ScimOptionsValidator : IValidateOptions<ScimOptions>
{
    public ValidateOptionsResult Validate(string? name, ScimOptions options)
    {
        var failures = new List<string>();
        if (options.MaxResults < 1)
        {
            failures.Add($"{nameof(ScimOptions.MaxResults)} must be greater than zero.");
        }

        if (options.CursorTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{nameof(ScimOptions.CursorTimeout)} must be greater than zero.");
        }
        else if (options.CursorTimeout.TotalSeconds > int.MaxValue)
        {
            failures.Add($"{nameof(ScimOptions.CursorTimeout)} must not exceed {int.MaxValue} seconds.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
