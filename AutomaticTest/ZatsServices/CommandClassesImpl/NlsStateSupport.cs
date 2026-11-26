// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. https://www.silabs.com
// SPDX-FileCopyrightText: Z-Wave Alliance https://z-wavealliance.org
using ZWave;
using ZWave.BasicApplication.Devices;
using ZWave.BasicApplication.Operations;
using ZWave.CommandClasses;
using ZWave.Devices;

namespace Zats.Services
{
    public class NlsStateSupport
    {
        public const byte Capability = 1;

        ActionToken _getToken;
        ActionToken _setToken;
        bool _started;
        SecuritySchemes _incomingScheme;

        public byte State { get; private set; }

        public void SetState(byte nlsState)
        {
            if (nlsState <= 1)
            {
                State = nlsState;
            }
        }

        public void Reset()
        {
            State = 0;
        }

        public void Attach(Device device)
        {
            if (_started)
            {
                return;
            }

            var txOptions = (ZWave.Enums.TransmitOptions)(TransmitOptions.Ack | TransmitOptions.AutoRoute | TransmitOptions.Explore);
            _getToken = device.ExecuteAsync(
                new NlsStateResponseOperation(device.Network, this, txOptions, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_GET.ID),
                null);
            _setToken = device.ExecuteAsync(
                new NlsStateResponseOperation(device.Network, this, txOptions, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID),
                null);
            _started = true;
        }

        public void Detach(Device device)
        {
            if (!_started)
            {
                return;
            }

            if (_getToken != null)
            {
                device.SessionClient.Cancel(_getToken);
            }
            if (_setToken != null)
            {
                device.SessionClient.Cancel(_setToken);
            }
            _getToken = null;
            _setToken = null;
            _started = false;
        }

        byte[] HandleIncoming(byte[] command)
        {
            return HandleCommand(command, _incomingScheme);
        }

        public byte[] HandleCommand(byte[] command, SecuritySchemes scheme)
        {
            if (scheme == SecuritySchemes.NONE || command == null || command.Length < 2
                || command[0] != COMMAND_CLASS_SECURITY_2_V2.ID)
            {
                return null;
            }

            if (command[1] == COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_GET.ID)
            {
                return CreateReport();
            }

            if (command[1] == COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID)
            {
                COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET set = command;
                if (set.nlsState.HasValue && set.nlsState.Value == 1)
                {
                    State = 1;
                }
                return null;
            }

            return null;
        }

        byte[] CreateReport()
        {
            var report = new COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_REPORT();
            var properties = new COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_REPORT.Tproperties1();
            properties.capability = Capability;
            properties.nlsState = State;
            report.properties1 = properties;
            return report;
        }

        sealed class NlsStateResponseOperation : ResponseDataExOperation
        {
            readonly NlsStateSupport _support;

            public NlsStateResponseOperation(NetworkViewPoint network, NlsStateSupport support, ZWave.Enums.TransmitOptions txOptions, byte commandId)
                : base(network,
                    new ResponseDataDelegate((options, dest, src, data) => support.HandleIncoming(data)),
                    txOptions,
                    ZWave.Enums.TransmitSecurityOptions.S2_TXOPTION_VERIFY_DELIVERY,
                    ZWave.Enums.TransmitOptions2.TRANSMIT_OPTION_2_TRANSPORT_SERVICE,
                    NodeTag.Empty,
                    COMMAND_CLASS_SECURITY_2_V2.ID,
                    commandId)
            {
                _support = support;
            }

            protected override void OnHandledDelayed(DataReceivedUnit ou)
            {
                if (ReceivedAchData.SecurityScheme == ZWave.Enums.SecuritySchemes.NONE)
                {
                    return;
                }

                _support._incomingScheme = (SecuritySchemes)ReceivedAchData.SecurityScheme;
                base.OnHandledDelayed(ou);
            }
        }
    }
}
