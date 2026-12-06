using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace RosterControl.Integrations;

/// <summary>Turns network exceptions into short messages people can act on ("check your connection").</summary>
public static class NetworkErrors
{
    public static string Describe(Exception ex, string service)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }:
                    return L.F("{0} is limiting requests right now; it will be retried later.", service);
                case HttpRequestException { StatusCode: HttpStatusCode.NotFound }:
                    return L.F("{0} doesn't have that file (404).", service);
                case HttpRequestException { StatusCode: { } code } when (int)code >= 500:
                    return L.F("{0} is having problems ({1}); try again later.", service, (int)code);
                case HttpRequestException { StatusCode: { } code }:
                    return L.F("{0} returned an error ({1}).", service, (int)code);
                case SocketException or HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError }:
                    return L.F("Can't reach {0}. Check your internet connection.", service);
                case TaskCanceledException or TimeoutException or OperationCanceledException:
                    return L.F("{0} didn't respond in time. Check your internet connection.", service);
                case JsonException:
                    return L.F("{0} sent data that couldn't be read; try again later.", service);
            }
        }
        return ex is HttpRequestException ? L.F("Can't reach {0}. Check your internet connection.", service) : ex.Message;
    }
}
