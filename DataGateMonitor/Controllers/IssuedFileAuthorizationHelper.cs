using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.Controllers;

public static class IssuedFileAuthorizationHelper
{
    public const string NotOwnerErrorKey = "ISSUED_FILE_NOT_OWNED";

    /// <summary>403 for a caller who tries to read or change a file issued to another user.</summary>
    public static ActionResult<ApiResponse<T>> ForbidNotOwner<T>() =>
        new(new ObjectResult(ApiResponse<string>.ErrorResponse(NotOwnerErrorKey))
        {
            StatusCode = StatusCodes.Status403Forbidden
        });
}
