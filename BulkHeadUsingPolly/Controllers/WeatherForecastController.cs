using BulkHeadUsingPolly.Services;
using Microsoft.AspNetCore.Mvc;
using Polly.Bulkhead;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace BulkHeadUsingPolly.Controllers
{

    [ApiController]
    [Route("api/weather")]
    public class WeatherController : ControllerBase
    {
        private readonly WeatherService _service;

        public WeatherController(WeatherService service)
        {
            _service = service;
        }

        [HttpGet]
        public async Task<IActionResult> Get(int seconds)
        {
            var result = await _service.GetWeatherAsync(seconds);
            return Ok(result);
        }
    }

}
