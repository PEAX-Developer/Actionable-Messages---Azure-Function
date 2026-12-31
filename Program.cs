/*
 * By David Barrett, Microsoft Ltd. Use at your own risk.  No warranties are given.
 * 
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 * FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 * AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 * LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
 * THE SOFTWARE.
 * */

using Azure.Data.Tables;
using Azure.Identity;
using FeedbackSample.Security;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

internal class Program
{
    private static void Main(string[] args)
    {
        // Configure the isolated worker host with telemetry, token validation, and table storage dependencies.
        var host = new HostBuilder()
            .ConfigureFunctionsWorkerDefaults()
            .ConfigureServices(services =>
            {
                services.AddApplicationInsightsTelemetryWorkerService();
                services.ConfigureFunctionsApplicationInsights();
                services.AddSingleton<IActionableMessageTokenValidator, ActionableMessageTokenValidator>();

                services.AddSingleton(sp =>
                {
                    IConfiguration configuration = sp.GetRequiredService<IConfiguration>();
                    string? tableServiceUri = configuration["FeedbackTableServiceUri"];

                    if (!string.IsNullOrWhiteSpace(tableServiceUri))
                    {
                        string? clientId = configuration["FeedbackStorageClientId"];
                        if (string.IsNullOrWhiteSpace(clientId))
                        {
                            throw new InvalidOperationException("FeedbackStorageClientId is required with FeedbackTableServiceUri.");
                        }

                        ManagedIdentityCredential credential = new(ManagedIdentityId.FromUserAssignedClientId(clientId));
                        return new TableServiceClient(new Uri(tableServiceUri), credential);
                    }

                    string? connectionString = configuration["FeedbackStorageConnection"] ?? configuration["AzureWebJobsStorage"];
                    if (string.IsNullOrWhiteSpace(connectionString))
                    {
                        throw new InvalidOperationException("Feedback storage is not configured.");
                    }

                    return new TableServiceClient(connectionString);
                });

                services.AddSingleton(sp =>
                {
                    var configuration = sp.GetRequiredService<IConfiguration>();
                    var tableServiceClient = sp.GetRequiredService<TableServiceClient>();
                    var tableName = configuration["FeedbackTableName"] ?? "feedback";

                    var tableClient = tableServiceClient.GetTableClient(tableName);
                    tableClient.CreateIfNotExists();
                    return tableClient;
                });
            })
            .Build();

        try
        {
            host.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Host terminated unexpectedly: {ex}");
            throw;
        }
    }
}