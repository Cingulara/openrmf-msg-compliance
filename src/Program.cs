// Copyright (c) Cingulara LLC 2025 and Tutela LLC 2025. All rights reserved.
// Licensed under the GNU GENERAL PUBLIC LICENSE Version 3, 29 June 2007 license. See LICENSE file in the project root for full license information.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NATS.Client.Core;
using NATS.Net;
using System.Text;
using System.Linq;
using NLog;
using NLog.Config;
using openrmf_msg_compliance.Models.NISTtoCCI;
using openrmf_msg_compliance.Classes;
using Newtonsoft.Json;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace openrmf_msg_compliance
{
    class Program
    {
        static async Task Main(string[] args)
        {
            // Configure MongoDB GUID serialization for legacy compatibility
            BsonSerializer.RegisterSerializer(new GuidSerializer(GuidRepresentation.CSharpLegacy));
            
            LogManager.Configuration = new XmlLoggingConfiguration($"{AppContext.BaseDirectory}nlog.config");
            var logger = LogManager.GetLogger("openrmf_msg_compliance");
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) // default
                LogManager.Configuration.Variables["logLevel"] = "Warn";
            else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) {
                switch (Environment.GetEnvironmentVariable("LOGLEVEL"))
                {
                    case "5":
                        LogManager.Configuration.Variables["logLevel"] = "Critical";
                        break;
                    case "4":
                        LogManager.Configuration.Variables["logLevel"] = "Error";
                        break;
                    case "3":
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                    case "2":
                        LogManager.Configuration.Variables["logLevel"] = "Info";
                        break;
                    case "1":
                        LogManager.Configuration.Variables["logLevel"] = "Debug";
                        break;
                    case "0":
                        LogManager.Configuration.Variables["logLevel"] = "Trace";
                        break;
                    default:
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                }
            }
            LogManager.ReconfigExistingLoggers();

            // load this one time for the service
            // load the current XML document to get all CCI to NIST Major Controls
            List<CciItem> cciItems = NistCciGenerator.LoadNistToCci();

            await using NatsClient c = RecordGenerator.GetNATSClient();

            logger.Info("setting up the OpenRMF compliance CCI Listing subscription by filter");
            Task asyncNewCCI = SubscribeAsync(c, "openrmf.compliance.cci", async natsargs =>
            {
                try
                {
                    logger.Info("New NATS subject: {0}", natsargs.Subject);
                    logger.Info("New NATS data: {0}", Encoding.UTF8.GetString(natsargs.Data));
                    string msg = JsonConvert.SerializeObject(cciItems);
                    logger.Info("Sending back compressed CCI listing Data for the Compliance API");
                    await natsargs.ReplyAsync(Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Error retrieving CCI full listing for the Compliance API");
                }
            });

            logger.Info("setting up the OpenRMF compliance CCI Listing by Control subscription by filter");
            Task asyncNewCCIControl = SubscribeAsync(c, "openrmf.compliance.cci.control", async natsargs =>
            {
                try
                {
                    logger.Info("New NATS subject: {0}", natsargs.Subject);
                    logger.Info("New NATS data: {0}", Encoding.UTF8.GetString(natsargs.Data));
                    string control = Encoding.UTF8.GetString(natsargs.Data);
                    string msg = "";
                    if (!string.IsNullOrEmpty(control))
                    {
                        var result = CCIListGenerator.GetCCIListing(control, cciItems);
                        msg = JsonConvert.SerializeObject(result);
                    }

                    logger.Info("Sending back compressed CCI listing Data for the Read API for control=" + control);
                    await natsargs.ReplyAsync(Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Error getting the CCI listing for the Read API on control {0}", Encoding.UTF8.GetString(natsargs.Data));
                }
            });

            logger.Info("setting up the OpenRMF compliance CCI References");
            Task asyncNewCCIReferences = SubscribeAsync(c, "openrmf.compliance.cci.references", async natsargs =>
            {
                try
                {
                    logger.Info("New NATS subject: {0}", natsargs.Subject);
                    logger.Info("New NATS data: {0}", Encoding.UTF8.GetString(natsargs.Data));
                    string cciNumber = Encoding.UTF8.GetString(natsargs.Data);
                    string msg = "";
                    if (!string.IsNullOrEmpty(cciNumber))
                    {
                        var result = cciItems.FirstOrDefault(x => x.cciId == cciNumber);
                        if (result != null)
                            msg = JsonConvert.SerializeObject(result);
                    }

                    logger.Info("Sending back compressed CCI Reference Data for the Read API for CCI " + cciNumber);
                    await natsargs.ReplyAsync(Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Error getting the CCI listing for the Read API on control {0}", Encoding.UTF8.GetString(natsargs.Data));
                }
            });

            await Task.WhenAll(asyncNewCCI, asyncNewCCIControl, asyncNewCCIReferences);
        }

        private static async Task SubscribeAsync(NatsClient client, string subject, Func<NatsMsg<byte[]>, Task> handler)
        {
            await foreach (NatsMsg<byte[]> message in client.SubscribeAsync<byte[]>(subject))
            {
                await handler(message);
            }
        }
    }
}
