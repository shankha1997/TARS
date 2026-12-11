using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class TeamRepository(IDbConnectionFactory db)
{
    public async Task<List<Team>> GetAllAsync()
    {
        using var c = db.Create();
        var teams = (await c.QueryAsync<Team>("SELECT * FROM dbo.Teams ORDER BY TeamName")).ToList();
        var members = (await c.QueryAsync<TeamMember>("SELECT * FROM dbo.TeamMembers ORDER BY MemberName")).ToList();
        foreach (var t in teams) t.Members = members.Where(m => m.TeamId == t.TeamId).ToList();
        return teams;
    }

    public async Task<Team?> GetAsync(int? teamId)
    {
        if (teamId is null) return null;
        using var c = db.Create();
        var t = await c.QuerySingleOrDefaultAsync<Team>("SELECT * FROM dbo.Teams WHERE TeamId=@teamId", new { teamId });
        if (t != null)
            t.Members = (await c.QueryAsync<TeamMember>("SELECT * FROM dbo.TeamMembers WHERE TeamId=@teamId ORDER BY MemberName", new { teamId })).ToList();
        return t;
    }

    public async Task<int> CreateAsync(string teamName, string leadName, string leadEmail)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "INSERT INTO dbo.Teams(TeamName,LeadName,LeadEmail) OUTPUT INSERTED.TeamId VALUES(@teamName,@leadName,@leadEmail)",
            new { teamName, leadName, leadEmail });
    }

    public async Task<bool> UpdateAsync(int teamId, string teamName, string leadName, string leadEmail)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("UPDATE dbo.Teams SET TeamName=@teamName, LeadName=@leadName, LeadEmail=@leadEmail WHERE TeamId=@teamId",
            new { teamId, teamName, leadName, leadEmail }) > 0;
    }

    /// Projects keep existing but are unassigned; members are removed by cascade.
    public async Task<bool> DeleteAsync(int teamId)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync("UPDATE dbo.Projects SET TeamId=NULL, UpdatedAt=SYSUTCDATETIME() WHERE TeamId=@teamId", new { teamId }, tx);
        var n = await c.ExecuteAsync("DELETE FROM dbo.Teams WHERE TeamId=@teamId", new { teamId }, tx);
        tx.Commit();
        return n > 0;
    }

    public async Task<int> AddMemberAsync(int teamId, string memberName, string email, string role)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "INSERT INTO dbo.TeamMembers(TeamId,MemberName,Email,Role) OUTPUT INSERTED.MemberId VALUES(@teamId,@memberName,@email,@role)",
            new { teamId, memberName, email, role });
    }

    public async Task<bool> DeleteMemberAsync(int teamId, int memberId)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("DELETE FROM dbo.TeamMembers WHERE TeamId=@teamId AND MemberId=@memberId", new { teamId, memberId }) > 0;
    }

    public async Task<int> CountProjectsAsync(int teamId)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Projects WHERE TeamId=@teamId", new { teamId });
    }
}
