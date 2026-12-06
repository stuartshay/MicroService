using MicroService.WebApi.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace MicroService.Test.Extensions
{
    public class ForwardedProtoTest
    {
        [Theory(DisplayName = "Forwarded proto - Cloud Run's X-Forwarded-Proto sets the scheme, elsewhere it is ignored")]
        [Trait("Category", "Unit")]
        [InlineData("CloudRun", "https")]
        [InlineData("Development", "http")]
        [InlineData("Docker", "http")]
        public async Task Scheme_Comes_From_XForwardedProto_Only_On_CloudRun(string environmentName, string expectedScheme)
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddLogging();
            await using var provider = services.BuildServiceProvider();

            string? scheme = null;
            string? remoteIp = null;
            var app = new ApplicationBuilder(provider);
            app.UseCloudRunForwardedProto(new TestHostEnvironment(environmentName));
            app.Run(context =>
            {
                scheme = context.Request.Scheme;
                remoteIp = context.Connection.RemoteIpAddress?.ToString();
                return Task.CompletedTask;
            });
            var pipeline = app.Build();

            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("microservice.example");
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("169.254.1.1");

            // Act
            await pipeline(context);

            // Assert: the scheme follows the header on Cloud Run; the client IP is never taken from it
            Assert.Equal(expectedScheme, scheme);
            Assert.Equal("169.254.1.1", remoteIp);
        }

        private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
        {
            public string EnvironmentName { get; set; } = environmentName;

            public string ApplicationName { get; set; } = "MicroService.WebApi";

            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
