using System.Security.Claims;
using DataGateMonitor.Services.Announcements;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;
using DataGateMonitor.SharedModels.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DataGateMonitor.Controllers;

[ApiController]
[Route("api/announcements")]
[Authorize]
public class AnnouncementsController(IAnnouncementService announcementService) : ControllerBase
{
    /// <summary>Latest announcements, newest first. Available to every signed-in user.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<GetAnnouncementsResponse>>> GetLatest(
        [FromQuery] GetAnnouncementsRequest request,
        CancellationToken cancellationToken)
    {
        var data = await announcementService.GetLatestAsync(request.Limit, cancellationToken);
        return Ok(ApiResponse<GetAnnouncementsResponse>.SuccessResponse(data));
    }

    /// <summary>Publishes an announcement to all users.</summary>
    [HttpPost]
    [Authorize(Roles = "Admin,App")]
    public async Task<ActionResult<ApiResponse<AnnouncementDto>>> Create(
        [FromBody] CreateAnnouncementRequest request,
        CancellationToken cancellationToken)
    {
        int? createdBy = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            ? userId
            : null;

        try
        {
            var dto = await announcementService.CreateAsync(request, createdBy, cancellationToken);
            return Ok(ApiResponse<AnnouncementDto>.SuccessResponse(dto));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<AnnouncementDto>.ErrorResponse(ex.Message));
        }
    }

    /// <summary>Withdraws an announcement.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin,App")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(
        [FromRoute] int id,
        CancellationToken cancellationToken)
    {
        if (!await announcementService.DeleteAsync(id, cancellationToken))
            return NotFound(ApiResponse<bool>.ErrorResponse("Announcement not found."));

        return Ok(ApiResponse<bool>.SuccessResponse(true));
    }
}
