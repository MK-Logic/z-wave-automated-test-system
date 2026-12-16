// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. https://www.silabs.com
// SPDX-FileCopyrightText: Z-Wave Alliance https://z-wavealliance.org
using System;
using ZWave;
using ZWave.BasicApplication.Devices;
using ZWave.BasicApplication.Operations;
using ZWave.CommandClasses;
using ZWave.Devices;

namespace Zats.Services
{
    /// <summary>
    /// Answers NLS State Get, NLS State Set and, as SIS or Primary Controller, NLS Node List Get
    /// of an emulated Security 2 version 2 node. The state lives in the NlsContext of the node's network.
    /// </summary>
    public class NlsStateSupport
    {
        public const byte Capability = 1;
        public const int DefaultMaxPayload = 46;
        public const int S2Overhead = 12;
        public const ushort FirstLongRangeNodeId = 256;

        ActionToken _getToken;
        ActionToken _setToken;
        ActionToken _nodeListToken;
        bool _started;

        public NlsStateSupport()
            : this(new NlsContext { NlsCapable = true })
        {
        }

        public NlsStateSupport(NlsContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public NlsContext Context { get; }

        public byte State
        {
            get { return Context.OwnNlsState; }
        }

        public int MaxPayloadClassic
        {
            get { return Context.MaxPayloadClassic; }
            set { Context.MaxPayloadClassic = value; }
        }

        public int MaxPayloadLongRange
        {
            get { return Context.MaxPayloadLongRange; }
            set { Context.MaxPayloadLongRange = value; }
        }

        /// <summary>
        /// Test override of the own NLS State. Accepts 0 and 1 only.
        /// </summary>
        public void SetState(byte nlsState)
        {
            Context.SetOwnStateForTest(nlsState);
        }

        /// <summary>
        /// Test override: own NLS State back to 0.
        /// </summary>
        public void Reset()
        {
            Context.SetOwnStateForTest(0);
        }

        public void Attach(Device device)
        {
            if (_started)
            {
                return;
            }

            ApplyMaxPayloadSizes(device, Context);

            var txOptions = (ZWave.Enums.TransmitOptions)(TransmitOptions.Ack | TransmitOptions.AutoRoute | TransmitOptions.Explore);
            _getToken = device.ExecuteAsync(
                NlsResponseOperation.Create(device.Network, this, txOptions, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_GET.ID),
                null);
            _setToken = device.ExecuteAsync(
                NlsResponseOperation.Create(device.Network, this, txOptions, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID),
                null);
            _nodeListToken = device.ExecuteAsync(
                NlsResponseOperation.Create(device.Network, this, txOptions, COMMAND_CLASS_SECURITY_2_V2.NLS_NODE_LIST_GET.ID),
                null);
            _started = true;
        }

        public void Detach(Device device)
        {
            if (!_started)
            {
                return;
            }

            foreach (var token in new[] { _getToken, _setToken, _nodeListToken })
            {
                if (token != null)
                {
                    device.SessionClient.Cancel(token);
                }
            }
            _getToken = null;
            _setToken = null;
            _nodeListToken = null;
            _started = false;
        }

        /// <summary>
        /// Handles one received Security 2 command.
        /// </summary>
        /// <returns>The response, or null if nothing is sent back.</returns>
        public byte[] HandleCommand(byte[] command, SecuritySchemes scheme, ushort srcNodeId = 0)
        {
            // CC:009F.02.11.11.001, CC:009F.02.13.11.001, CC:009F.02.0F.11.001: NLS commands are only accepted securely.
            if (scheme == SecuritySchemes.NONE || command == null || command.Length < 2
                || command[0] != COMMAND_CLASS_SECURITY_2_V2.ID)
            {
                return null;
            }

            if (command[1] == COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_GET.ID)
            {
                return CreateStateReport();
            }

            if (command[1] == COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID)
            {
                if (command.Length >= 3)
                {
                    Context.HandleStateSet(command[2]);
                }
                return null;
            }

            if (command[1] == COMMAND_CLASS_SECURITY_2_V2.NLS_NODE_LIST_GET.ID)
            {
                return CreateNodeListReport(command, srcNodeId);
            }

            return null;
        }

        byte[] CreateStateReport()
        {
            var report = new COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_REPORT();
            var properties = new COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_REPORT.Tproperties1();
            properties.capability = Capability;
            properties.nlsState = Context.OwnNlsState;
            report.properties1 = properties;
            return report;
        }

        byte[] CreateNodeListReport(byte[] command, ushort srcNodeId)
        {
            // Nodes know the SIS supports this command because it enabled NLS for them.
            if (!Context.NlsCapable || !Context.IsSisOrPrimary || Context.OwnNlsState != 1 || command.Length < 4)
            {
                return null;
            }

            ushort startNodeId = (ushort)(((command[2] & 0x0F) << 8) | command[3]);
            int maxPayload = srcNodeId >= FirstLongRangeNodeId ? MaxPayloadLongRange : MaxPayloadClassic;
            return NlsNodeListCodec.BuildReport(Context.Registry.Snapshot(), startNodeId, maxPayload - S2Overhead);
        }

        /// <summary>
        /// Reads the maximum payload sizes from the Serial API into the NlsContext (NLS Node List Report size).
        /// </summary>
        public static void ApplyMaxPayloadSizes(Device device, NlsContext context)
        {
            context.MaxPayloadClassic = ReadMaxPayloadSize(() => device.GetMaxPayloadSize());
            context.MaxPayloadLongRange = ReadMaxPayloadSize(() => device.GetMaxLRPayloadSize());
        }

        static int ReadMaxPayloadSize(Func<GetMaxPayloadSizeResult> read)
        {
            try
            {
                var result = read();
                if (result != null && result && result.MaxPayloadSize > 0)
                {
                    return result.MaxPayloadSize;
                }
            }
            catch (Exception)
            {
                // Firmware without the Serial API Setup sub-command: keep the smallest classic payload.
            }
            return DefaultMaxPayload;
        }

        /// <summary>
        /// One response operation per NLS command. The security scheme and source of each received frame
        /// are read from that frame, so the operations do not share state.
        /// </summary>
        sealed class NlsResponseOperation : ResponseDataExOperation
        {
            SecuritySchemes _scheme;
            ushort _srcNodeId;

            NlsResponseOperation(NetworkViewPoint network, ResponseDataDelegate callback, ZWave.Enums.TransmitOptions txOptions, byte commandId)
                : base(network,
                    callback,
                    txOptions,
                    ZWave.Enums.TransmitSecurityOptions.S2_TXOPTION_VERIFY_DELIVERY,
                    ZWave.Enums.TransmitOptions2.TRANSMIT_OPTION_2_TRANSPORT_SERVICE,
                    NodeTag.Empty,
                    COMMAND_CLASS_SECURITY_2_V2.ID,
                    commandId)
            {
            }

            public static NlsResponseOperation Create(NetworkViewPoint network, NlsStateSupport support, ZWave.Enums.TransmitOptions txOptions, byte commandId)
            {
                NlsResponseOperation operation = null;
                operation = new NlsResponseOperation(network,
                    (options, dest, src, data) => support.HandleCommand(data, operation._scheme, operation._srcNodeId),
                    txOptions,
                    commandId);
                return operation;
            }

            protected override void OnHandledDelayed(DataReceivedUnit ou)
            {
                if (ReceivedAchData.SecurityScheme == ZWave.Enums.SecuritySchemes.NONE)
                {
                    return;
                }

                _scheme = (SecuritySchemes)ReceivedAchData.SecurityScheme;
                _srcNodeId = ReceivedAchData.SrcNode.Id;
                base.OnHandledDelayed(ou);
            }
        }
    }
}
