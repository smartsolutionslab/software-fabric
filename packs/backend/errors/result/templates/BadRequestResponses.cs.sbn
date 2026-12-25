using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder;

public static class BadRequestResponses
{
    extension(IApplicationBuilder app)
    {
        /// <summary>
        /// Problem details for a 400 without a body: what a minimal API answers outside Development for a request it cannot
        /// bind, such as an identifier that is no Guid. Every other status without a body stays as it is.
        /// </summary>
        public IApplicationBuilder UseBadRequestResponses() =>
            app.UseStatusCodePages(async context =>
            {
                var http = context.HttpContext;
                if (http.Response.StatusCode != StatusCodes.Status400BadRequest) return;

                var problem = new ProblemDetailsContext { HttpContext = http };
                await http.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(problem);
            });
    }
}
