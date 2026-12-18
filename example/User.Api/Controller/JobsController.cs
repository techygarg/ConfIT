using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace User.Api.Controller
{
    /// <summary>
    ///     Work that settles after the call returns, so a test has something to poll. Every count is per job and kept in
    ///     memory, so the answers depend on how many times a job was read, never on the clock: deterministic for a test
    ///     that retries. A job read through <c>api/jobs/{id}</c> is pending twice and done on the third read;
    ///     <c>api/jobs/{id}/slow-first</c> is slow only the first time it is read.
    /// </summary>
    [ApiController]
    public class JobsController : ControllerBase
    {
        private const int ReadsUntilDone = 3;
        private static readonly TimeSpan FirstReadDelay = TimeSpan.FromMilliseconds(1500);

        private static readonly ConcurrentDictionary<string, int> PollReads = new();
        private static readonly ConcurrentDictionary<string, int> SlowReads = new();

        [HttpPost("api/jobs")]
        public IActionResult Create()
        {
            var id = Guid.NewGuid().ToString();
            PollReads[id] = 0;
            SlowReads[id] = 0;
            return Created($"api/jobs/{id}", new { id, status = "pending" });
        }

        [HttpGet("api/jobs/{id}")]
        public IActionResult Get(string id)
        {
            if (!PollReads.ContainsKey(id)) return NotFound();

            var reads = PollReads.AddOrUpdate(id, 1, (_, current) => current + 1);
            return Ok(new { id, status = reads >= ReadsUntilDone ? "done" : "pending", reads });
        }

        [HttpGet("api/jobs/{id}/slow-first")]
        public async Task<IActionResult> GetSlowFirst(string id)
        {
            if (!SlowReads.ContainsKey(id)) return NotFound();

            var reads = SlowReads.AddOrUpdate(id, 1, (_, current) => current + 1);
            if (reads == 1)
                await Task.Delay(FirstReadDelay, HttpContext.RequestAborted);

            return Ok(new { id, reads });
        }
    }
}
