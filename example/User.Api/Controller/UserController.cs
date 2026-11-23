using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using User.Api.Operation.Command;
using User.Api.Operation.Query;

namespace User.Api.Controller
{
    public class UserController : ApiBaseController
    {
        private readonly IMediator _mediator;

        public UserController(IMediator mediator) =>
            _mediator = mediator;

        [HttpGet("{email}")]
        public async Task<IActionResult> UserByEmail([FromRoute, Required] string email) =>
            Ok(await _mediator.Send(new UserByEmailQuery { EmailId = email }));

        [HttpGet("{id:int}")]
        public async Task<IActionResult> UserById([FromRoute, Required] int id) =>
            Ok(await _mediator.Send(new UserByIdQuery { Id = id }));

        [HttpGet("search")]
        public async Task<IActionResult> Search([FromQuery, Required] string email, [FromQuery] int? minAge) =>
            Ok(await _mediator.Send(new UserSearchQuery { Email = email, MinAge = minAge }));

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateUserCommand user)
        {
            var created = await _mediator.Send(user);
            return Created($"/api/user/{created.Id}", created);
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete([FromRoute, Required] int id)
        {
            await _mediator.Send(new DeleteUserCommand { Id = id });
            return NoContent();
        }
    }
}