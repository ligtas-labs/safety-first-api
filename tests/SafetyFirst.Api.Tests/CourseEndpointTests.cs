using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SafetyFirst.Api.Validation;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class CourseEndpointTests
{
    [LocalPostgresFact]
    public async Task Course_title_limit_applies_to_creation_and_edits()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        await fixture.AddManagerAsync();
        var client = fixture.Client;
        var valid = new string('A', FieldLengths.CourseTitle);
        var tooLong = valid + "B";

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/courses", new { title = tooLong })).StatusCode);
        var created = await client.PostAsJsonAsync("/api/courses", new { title = valid });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var course = await created.Content.ReadFromJsonAsync<JsonElement>();
        var path = $"/api/courses/{course.GetProperty("id").GetGuid()}";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync(path, new { title = tooLong })).StatusCode);
        var items = await client.GetFromJsonAsync<JsonElement>("/api/courses");
        Assert.Equal(valid, Assert.Single(items.EnumerateArray()).GetProperty("title").GetString());
    }

    [LocalPostgresFact]
    public async Task Course_and_bulk_assignments_allow_shared_courses_with_private_class_lists()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (moderator, school) = await fixture.AddManagerAsync();
        var course = await fixture.AddCourseAsync("Shared");
        var extra = await fixture.AddCourseAsync("Extra");
        var one = await fixture.InviteTeacherAsync(moderator);
        fixture.SignIn(one);
        var firstId = (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        var two = await fixture.InviteTeacherAsync(moderator);
        fixture.SignIn(two);
        var secondId = (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        var courseTeachers = $"/api/courses/{course}/teachers";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(courseTeachers)).StatusCode);

        fixture.SignIn(moderator);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync(courseTeachers,
            new { teacherIds = new[] { firstId } })).StatusCode);
        const string bulk = "/api/organization/members/course-assignments";
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(bulk,
            new { teacherIds = new[] { firstId, Guid.NewGuid() }, courseIds = new[] { extra } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(bulk,
            new { teacherIds = new[] { firstId, secondId }, courseIds = new[] { course } })).StatusCode);
        var teachers = await client.GetFromJsonAsync<JsonElement>(courseTeachers);
        Assert.Equal(2, teachers.EnumerateArray().Count(row => row.GetProperty("assigned").GetBoolean()));

        var ownedClasses = new Dictionary<string, Guid>();
        foreach (var teacher in new[] { one, two })
        {
            fixture.SignIn(teacher);
            var assigned = await client.GetFromJsonAsync<JsonElement>("/api/courses");
            Assert.Equal(course, Assert.Single(assigned.EnumerateArray()).GetProperty("id").GetGuid());
            var created = await client.PostAsJsonAsync("/api/classes",
                new { courseId = course, startsOn = ApiTestHost.Today, endsOn = ApiTestHost.Today.AddDays(1) });
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            ownedClasses.Add(teacher, (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        }
        foreach (var teacher in new[] { one, two })
        {
            fixture.SignIn(teacher);
            var classes = await client.GetFromJsonAsync<JsonElement>("/api/classes");
            Assert.Equal(ownedClasses[teacher], Assert.Single(classes.EnumerateArray()).GetProperty("id").GetGuid());
            var otherId = ownedClasses[teacher == one ? two : one];
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/classes/{otherId}/archive", null)).StatusCode);
        }
        fixture.SignIn(one);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/classes/{ownedClasses[one]}/archive", null)).StatusCode);
        fixture.SignIn(two);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray());
        fixture.SignIn(one);
        var archived = (await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray();
        Assert.Equal(ownedClasses[one], Assert.Single(archived).GetProperty("id").GetGuid());

        var student = await fixture.AddStudentAsync(school, "Synthetic student");
        var studentId = (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/members")).StatusCode);
        fixture.SignIn(moderator);
        var classInput = new { courseId = course, startsOn = ApiTestHost.Today, endsOn = ApiTestHost.Today.AddDays(1) };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes", classInput)).StatusCode);
        const string status = "/api/organization/members/status";
        var members = new[] { firstId, studentId };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(status, new { userIds = members, disabled = true })).StatusCode);
        fixture.SignIn(one);
        Assert.Equal("teacherSuspended", (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/classes?archived=true")).StatusCode);
        fixture.SignIn(student);
        Assert.Equal("studentSuspended", (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/classes")).StatusCode);
        fixture.SignIn(moderator);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(status, new { userIds = members, disabled = false })).StatusCode);
        fixture.SignIn(one);
        Assert.Equal(course, Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray()).GetProperty("id").GetGuid());
        fixture.SignIn(student);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/classes")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Managers_assign_only_school_courses_and_teachers_can_only_create_assigned_classes()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, _) = await fixture.AddManagerAsync();
        var assignedCourse = await fixture.AddCourseAsync("Assigned");
        var otherCourse = await fixture.AddCourseAsync("Unassigned");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        var teacherId = (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        var path = $"/api/organization/members/{teacherId}/courses";
        var today = ApiTestHost.Today;
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(path, new { courseIds = new[] { assignedCourse } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes", new { courseId = assignedCourse, startsOn = today, endsOn = today })).StatusCode);

        var (otherManager, _) = await fixture.AddManagerAsync();
        var foreignCourse = await fixture.AddCourseAsync("Other school");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(path, new { courseIds = new[] { foreignCourse } })).StatusCode);

        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync(path, new { courseIds = new[] { assignedCourse } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(path, new { courseIds = new[] { foreignCourse } })).StatusCode);
        var options = (await client.GetFromJsonAsync<JsonElement>(path)).EnumerateArray();
        Assert.Equal(assignedCourse, Assert.Single(options, c => c.GetProperty("assigned").GetBoolean()).GetProperty("id").GetGuid());

        fixture.SignIn(teacher);
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog");
        Assert.Equal(assignedCourse, catalog.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(1, catalog.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes", new { courseId = otherCourse, startsOn = today, endsOn = today })).StatusCode);
        var created = await client.PostAsJsonAsync("/api/classes", new { courseId = assignedCourse, startsOn = today, endsOn = today.AddDays(1) });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var classroom = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync(path, new { courseIds = Array.Empty<Guid>() })).StatusCode);
        fixture.SignIn(teacher);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray());
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == classroom);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes", new { courseId = assignedCourse, startsOn = today, endsOn = today })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/classes/{classroom}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/classes/{classroom}/republish", new { endsOn = today })).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Course_creation_editing_and_catalog_filters_use_organization_and_teacher_scope()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, organizationId) = await fixture.AddManagerAsync();
        var today = ApiTestHost.Today;
        var initialCourseId = await fixture.AddCourseAsync("Class A");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        await fixture.AddClassAsync(initialCourseId, today, today.AddDays(7));
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses", new { title = "   " })).StatusCode);
        var courseResponse = await client.PostAsJsonAsync("/api/courses", new { title = "Occupational Safety and Health", code = "engg 1030" });
        Assert.Equal(HttpStatusCode.OK, courseResponse.StatusCode);
        var courseId = (await courseResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/courses",
            new { title = "Duplicate", code = " ENGG 1030 " })).StatusCode);
        var coursePath = $"/api/courses/{courseId}";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync(coursePath, new { title = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/api/courses/{Guid.NewGuid()}",
            new { title = "Missing" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/courses/{initialCourseId}",
            new { title = "Duplicate", code = " engg 1030 " })).StatusCode);
        fixture.SignIn(teacher);
        var firstOfferingResult = await fixture.AddClassAsync(courseId, today, today.AddDays(30), "749");
        await fixture.AddClassAsync(courseId, today, today.AddDays(30), "750");
        fixture.SignIn(manager);
        var offeringId = firstOfferingResult.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(coursePath,
            new { title = " Construction Safety ", code = " engg 1030 " })).StatusCode);
        var firstPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=0&limit=1");
        var secondPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=1&limit=1");
        Assert.Equal(2, firstPage.GetProperty("total").GetInt32());
        Assert.Equal(initialCourseId, Assert.Single(firstPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var pagedCourse = Assert.Single(secondPage.GetProperty("items").EnumerateArray());
        Assert.Equal(courseId, pagedCourse.GetProperty("id").GetGuid());
        Assert.Equal(2, pagedCourse.GetProperty("activeClassCount").GetInt32());
        var filteredPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?search=engg&activity=with-classes");
        Assert.Equal(1, filteredPage.GetProperty("total").GetInt32());
        Assert.Equal(courseId, Assert.Single(filteredPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var noActiveClasses = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?activity=without-classes");
        Assert.Equal(0, noActiveClasses.GetProperty("total").GetInt32());
        var sortedPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?sort=title&direction=desc&limit=1");
        Assert.Equal(courseId, Assert.Single(sortedPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?sort=unknown")).StatusCode);
        var pastEnd = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=20&limit=1");
        Assert.Empty(pastEnd.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?offset=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?limit=51")).StatusCode);
        await fixture.AddStudentAsync(organizationId, "Learner");
        var code = firstOfferingResult.GetProperty("joinCode").GetString();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);
        var joined = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        var offering = Assert.Single(joined.EnumerateArray(), row => row.GetProperty("id").GetGuid() == offeringId);
        Assert.Equal("ENGG 1030", offering.GetProperty("courseCode").GetString());
        Assert.Equal("749", offering.GetProperty("stubCode").GetString());
        Assert.Equal("Construction Safety", offering.GetProperty("name").GetString());

        var invitedSubject = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(invitedSubject);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/courses", new { title = "Manager only" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync(coursePath,
            new { title = "Cannot edit shared catalog" })).StatusCode);

        await fixture.AddStudentAsync(organizationId, "New learner");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses/catalog")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Publishing_preserves_class_history_and_requires_manager_access()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, _) = await fixture.AddManagerAsync();
        var today = ApiTestHost.Today;
        var activeCourse = await fixture.AddCourseAsync("Course with active offerings");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        await fixture.AddClassAsync(activeCourse, today, today.AddDays(7));
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/courses/{activeCourse}/unpublish", null)).StatusCode);
        var publicationCourse = await client.PostAsJsonAsync("/api/courses", new { title = "Course publication fixture" });
        var publicationId = (await publicationCourse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var publicationPath = $"/api/courses/{publicationId}";
        fixture.SignIn(teacher);
        await fixture.AssignCourseToSignedInTeacherAsync(publicationId);
        var historicalClass = await client.PostAsJsonAsync("/api/classes",
            new { courseId = publicationId, startsOn = today.AddDays(-7), endsOn = today.AddDays(-1) });
        Assert.Equal(HttpStatusCode.OK, historicalClass.StatusCode);
        var historicalClassId = (await historicalClass.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        fixture.SignIn(manager);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/unpublish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/unpublish", null)).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == publicationId);
        var unpublished = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?unpublished=true");
        Assert.Equal(publicationId, Assert.Single(unpublished.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes",
            new { courseId = publicationId, startsOn = today, endsOn = today })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/classes/{historicalClassId}/republish",
            new { endsOn = today })).StatusCode);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == historicalClassId && row.GetProperty("courseId").GetGuid() == publicationId);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/publish", null)).StatusCode);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == publicationId);
        var invited = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(invited);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(publicationPath + "/unpublish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(publicationPath + "/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses/catalog?unpublished=true")).StatusCode);
    }
}
