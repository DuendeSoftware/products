// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.UserManagement.Scim.Internal;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimPaginationTests
{
    [Theory]
    [InlineData("next", null)]
    [InlineData("next", "")]
    [InlineData("previous", null)]
    [InlineData("previous", "")]
    public void Missing_token_when_storage_reports_more_results_throws(string direction, string? token)
    {
        var exception = Should.Throw<InvalidOperationException>(
            () => ScimPagination.GetContinuationToken(token, hasMore: true, direction));

        exception.Message.ShouldContain(direction);
    }
}
