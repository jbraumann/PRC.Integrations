using System;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Grpc.Net.Client;
using P = PRC.GRPC;

namespace PRC.Unity
{
    /// <summary>
    /// Opens a gRPC channel to a PRC Server. The calls go through the services that PRC.GRPC
    /// generates from PRC's prc.proto, whose messages are documented there.
    /// </summary>
    public static class PrcConnection
    {
        public static GrpcChannel Open(string address)
        {
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = AcceptCertificate };
            return GrpcChannel.ForAddress(address, new GrpcChannelOptions
            {
                HttpHandler = handler,
                // Robot meshes and long simulations exceed the 4 MB default.
                MaxReceiveMessageSize = null,
                MaxSendMessageSize = null
            });
        }

        public static P.ParametricRobotControlService.ParametricRobotControlServiceClient Service(GrpcChannel channel) =>
            new P.ParametricRobotControlService.ParametricRobotControlServiceClient(channel);

        /// <summary>A deadline this many seconds from now.</summary>
        public static DateTime Seconds(double seconds) => DateTime.UtcNow.AddSeconds(seconds);

        /// <summary>
        /// The PRC Server signs its connection with its own certificate, which it adds to the
        /// computer's trusted certificates on its first start. A server on this computer is
        /// accepted even if that has not happened; any other server needs a trusted certificate.
        /// </summary>
        static bool AcceptCertificate(HttpRequestMessage request, X509Certificate2 certificate, X509Chain chain, SslPolicyErrors errors)
        {
            return errors == SslPolicyErrors.None || request.RequestUri.IsLoopback;
        }
    }
}
