using Microsoft.AspNetCore.Mvc;
using Tars.Api.Data;
using Tars.Api.Models;

namespace Tars.Api.Controllers;

[Route("api/teams")]
public sealed class TeamsController(TeamRepository teams) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<Team>>> GetAll() => await teams.GetAllAsync();

    [HttpGet("{teamId:int}")]
    public async Task<ActionResult<Team>> Get(int teamId) =>
        await teams.GetAsync(teamId) is { } t ? t : NotFoundError($"Team {teamId} was not found.");

    [HttpPost]
    public async Task<ActionResult<Team>> Create(TeamUpsertDto dto)
    {
        var lead = dto.LeadName.Trim();
        var id = await teams.CreateAsync(Clean(dto.TeamName) ?? $"Team - {lead}", lead, dto.LeadEmail.Trim());
        return CreatedAtAction(nameof(Get), new { teamId = id }, await teams.GetAsync(id));
    }

    [HttpPut("{teamId:int}")]
    public async Task<ActionResult<Team>> Update(int teamId, TeamUpsertDto dto)
    {
        var lead = dto.LeadName.Trim();
        if (!await teams.UpdateAsync(teamId, Clean(dto.TeamName) ?? $"Team - {lead}", lead, dto.LeadEmail.Trim()))
            return NotFoundError($"Team {teamId} was not found.");
        return (await teams.GetAsync(teamId))!;
    }

    [HttpDelete("{teamId:int}")]
    public async Task<IActionResult> Delete(int teamId) =>
        await teams.DeleteAsync(teamId) ? NoContent() : NotFoundError($"Team {teamId} was not found.");

    [HttpPost("{teamId:int}/members")]
    public async Task<ActionResult<TeamMember>> AddMember(int teamId, MemberCreateDto dto)
    {
        var team = await teams.GetAsync(teamId);
        if (team is null) return NotFoundError($"Team {teamId} was not found.");
        if (team.Members.Any(m => m.Email.Equals(dto.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
            return ConflictError($"{dto.Email} is already a member of {team.TeamName}.");
        var role = Clean(dto.Role) ?? "Developer";
        var id = await teams.AddMemberAsync(teamId, dto.MemberName.Trim(), dto.Email.Trim(), role);
        return new TeamMember { MemberId = id, TeamId = teamId, MemberName = dto.MemberName.Trim(), Email = dto.Email.Trim(), Role = role };
    }

    [HttpDelete("{teamId:int}/members/{memberId:int}")]
    public async Task<IActionResult> DeleteMember(int teamId, int memberId) =>
        await teams.DeleteMemberAsync(teamId, memberId) ? NoContent() : NotFoundError("Team member was not found.");
}
