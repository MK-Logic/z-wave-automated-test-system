// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using Utils;
using Zats.Services.CommandClassesImpl;
using ZWave;
using ZWave.BasicApplication;
using ZWave.BasicApplication.Operations;
using ZWave.Devices;

namespace Zats.Services
{
    [CommandClassName("Time Command Class")]
    [CommandClassId(COMMAND_CLASS_TIME_V3.ID)]
    [MinVersion(1)]
    [MaxVersion(3)]
    public class TimeSupport : CommandClassSupport
    {
        private TimeSupportData SupportData { get; set; }

        public override CommandClassSupportData CommandClassSupportData
        {
            get { return SupportData; }
            set { SupportData = (TimeSupportData)value; }
        }

        private SvResultNames ResultForSv = SvResultNames.Undefined;


        public TimeSupport()
            : this(new TimeSupportData() { }) { }

        public TimeSupport(TimeSupportData timeSupportData)
            : base(COMMAND_CLASS_TIME_V3.ID)
        {
            SupportData = timeSupportData;
        }


        protected override void OnHandledDelayed(DataReceivedUnit ou)
        {
            ou.SetNextActionItems();

            if (MatchesDestinationEndPoint())
            {
                var sendDstNode = new NodeTag(ReceivedAchData.DstNode.Id, DstNode.EndPointId);
                var sendSrcNode = ReceivedAchData.SrcNode;
                byte[] command = ReceivedAchData.Command;
                var scheme = ReceivedAchData.SecurityScheme;
                bool isHandlingAllowed = IsHandlingAllowed(Network, command, scheme, Secure);
                bool isAnsweringAllowed = IsAnsweringAllowed();

                ResultForSv = SvResultNames.Undefined;
                if (command != null && command.Length > 1)
                {
                    byte[] rpt = null;

                    if (command[1] == COMMAND_CLASS_TIME_V3.TIME_GET.ID && isAnsweringAllowed)
                    {
                        rpt = (COMMAND_CLASS_TIME_V3.TIME_REPORT)SupportData;
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.DATE_GET.ID && isAnsweringAllowed)
                    {
                        rpt = (COMMAND_CLASS_TIME_V3.DATE_REPORT)SupportData;
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.TIME_OFFSET_GET.ID && isAnsweringAllowed)
                    {
                        rpt = (COMMAND_CLASS_TIME_V3.TIME_OFFSET_REPORT)SupportData;
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.TIME_SET.ID && isHandlingAllowed)
                    {
                        // CC:006C.01.01.11.00F Undefined: Supervision answers NO_SUPPORT if not received with the highest scheme
                        ResultForSv = IsReceivedWithHighestScheme(scheme, "TIME_SET")
                            ? HandleTimeSet(command, sendSrcNode)
                            : SvResultNames.Undefined;
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.TIME_REPORT.ID && isHandlingAllowed)
                    {
                        // CC:008A.03.09.12.001 accept TIME_REPORT for time synchronization
                        if (IsReceivedWithHighestScheme(scheme, "TIME_REPORT"))
                        {
                            HandleTimeReport(command);
                        }
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.DATE_SET.ID && isHandlingAllowed)
                    {
                        // CC:006C.01.01.11.00F Undefined: Supervision answers NO_SUPPORT if not received with the highest scheme
                        ResultForSv = IsReceivedWithHighestScheme(scheme, "DATE_SET")
                            ? HandleDateSet(command, sendSrcNode)
                            : SvResultNames.Undefined;
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.DATE_REPORT.ID && isHandlingAllowed)
                    {
                        // according to CC:008A.03.09.12.001 accept TIME_REPORT for time synchronization (but not in the spec, yet)
                        if (IsReceivedWithHighestScheme(scheme, "DATE_REPORT"))
                        {
                            HandleDateReport(command);
                        }
                    }
                    else if (command[1] == COMMAND_CLASS_TIME_V3.TIME_OFFSET_SET.ID && isHandlingAllowed)
                    {
                        // Not supported: FAIL at the highest scheme
                        // CC:006C.01.01.11.00F Undefined: Supervision answers NO_SUPPORT if not received with the highest scheme
                        ResultForSv = IsReceivedWithHighestScheme(scheme, "TIME_OFFSET_SET")
                            ? SvResultNames.Failed
                            : SvResultNames.Undefined;
                    }


                    if (rpt != null && isAnsweringAllowed)
                    {
                        ApiOperation sendData = new SendDataExOperation(_network, sendDstNode, sendSrcNode, rpt, TxOptions, TxSecOptions, scheme, TxOptions2);
                        ou.SetNextActionItems(sendData);
                    }

                    CommandCallback(command, sendDstNode.EndPointId);
                }
            }
        }

        public override void SupervisionCallback(COMMAND_CLASS_SUPERVISION.SUPERVISION_GET supervisionGet,
                                                 COMMAND_CLASS_SUPERVISION.SUPERVISION_REPORT supervisionReport)
        {
            {
                if (ResultForSv == SvResultNames.Undefined || supervisionGet.encapsulatedCommand[0] != CommandClassId)
                {
                    supervisionReport.status = (byte)SvStatusNames.NoSupport;
                    return;
                }

                supervisionReport.status = (byte)SvStatusNames.Fail;  // FAIL as default
                switch (supervisionGet.encapsulatedCommand[1])
                {
                    case COMMAND_CLASS_TIME_V3.TIME_SET.ID:
                    case COMMAND_CLASS_TIME_V3.TIME_OFFSET_SET.ID:
                    case COMMAND_CLASS_TIME_V3.DATE_SET.ID:
                        if (ResultForSv == SvResultNames.Successful)
                            supervisionReport.status = (byte)SvStatusNames.Success;
                        break;
                }
                ResultForSv = SvResultNames.Undefined;
            }
        }

        /// <summary>
        /// CC:008A.03.00.41.001 (V3+): Set-type and Report-type commands are only accepted
        /// if received using the highest granted security scheme of the EDE.
        /// </summary>
        private bool IsReceivedWithHighestScheme(ZWave.Enums.SecuritySchemes scheme, string commandName)
        {
            var highestScheme = Network.GetHighestSecurityScheme();
            if (Version < 3 || scheme == highestScheme)
            {
                return true;
            }

            LogToHost(LogLevel.Info, string.Format(
                "{0} ignored, received with scheme {1} instead of the highest granted scheme {2}",
                commandName, scheme, highestScheme));
            return false;
        }

        // The one logging path of this CC: logged to the frontend of the host (SupportDelegates.LogMessage, wired by
        // the EDE only) and always into the test report or backend console, regardless of the log level.
        private void LogToHost(LogLevel level, string message)
        {
            SupportDelegates?.LogMessage?.Invoke(LogLocation.Frontend, level,
                $"{CommandClassShortName} CC @ {EndPointName}: {message}");
            CommandClassSupportUtils.ReportAddLog(Math.Max(SupportData.LogLevel, 1), "{0} CC @ {1}: {2}",
                CommandClassShortName, EndPointName, message);
        }

        private SvResultNames HandleTimeSet(COMMAND_CLASS_TIME_V3.TIME_SET command, NodeTag sendSrcNode)
        {
            var svResult = HandleTimeSet(command.properties1.hour, command.minute, command.second);

            if (svResult == SvResultNames.Successful)
            {
                SendUnsolicitedReport((COMMAND_CLASS_TIME_V3.TIME_REPORT)SupportData, sendSrcNode);
            }

            return svResult;
        }

        private void HandleTimeReport(COMMAND_CLASS_TIME_V3.TIME_REPORT command)
        {
            HandleTimeSet(command.properties1.hourLocalTime, command.minuteLocalTime, command.secondLocalTime);
        }

        private SvResultNames HandleTimeSet(byte hour, byte minute, byte second)
        {
            if (SupportData.TimeSource != TimeSource.ZWave && SupportData.RtcFailure == false)
            {
                // CC: 008A.03.02.11.006 ignore TIME_SET if Time Source is not Z-Wave and RTC is working
                return SvResultNames.Failed;
            }

            DateTime newDateTime = new DateTime(
                SupportData.DeviceDateTime.Year,
                SupportData.DeviceDateTime.Month,
                SupportData.DeviceDateTime.Day,
                hour,
                minute,
                second);

            SupportData.InternalOffset = newDateTime - DateTime.Now;

            SupportDelegates?.DeviceDataUpdate(this);

            return SvResultNames.Successful;
        }

        private SvResultNames HandleDateSet(COMMAND_CLASS_TIME_V3.DATE_SET command, NodeTag sendSrcNode)
        {
            var svResult = HandleDateSet(
                Tools.ByteArrayToUInt16(command.year),
                command.month,
                command.day);

            if (svResult == SvResultNames.Successful)
            {
                SendUnsolicitedReport((COMMAND_CLASS_TIME_V3.DATE_REPORT)SupportData, sendSrcNode);
            }
            return svResult;
        }

        private void HandleDateReport(COMMAND_CLASS_TIME_V3.DATE_REPORT command)
        {
            HandleDateSet(
                Tools.ByteArrayToUInt16(command.year),
                command.month,
                command.day);
        }

        private SvResultNames HandleDateSet(UInt16 year, byte month, byte day)
        {
            if (SupportData.TimeSource != TimeSource.ZWave && SupportData.RtcFailure == false)
            {
                // CC: 008A.03.02.11.006 ignore TIME_SET if Time Source is not Z-Wave and RTC is working
                return SvResultNames.Failed;
            }

            DateTime newDateTime = new DateTime(
                year,
                month,
                day,
                SupportData.DeviceDateTime.Hour,
                SupportData.DeviceDateTime.Minute,
                SupportData.DeviceDateTime.Second);

            SupportData.InternalOffset = newDateTime - DateTime.Now;

            SupportDelegates?.DeviceDataUpdate(this);

            return SvResultNames.Successful;
        }


        public override void UpdateSupportData(CommandClassSupportData data)
        {
            if (data is TimeSupportData newData)
            {
                SupportData.DestinationNodeId = newData.DestinationNodeId;
                SupportData.ForceNonSecure = newData.ForceNonSecure;

                if (newData.TriggerTimeGet)
                {
                    // UI-Button 'Trigger Time Get', ignore other newData members for this click
                    SendTimeGet(SupportData.DestinationNodeId, SupportData.ForceNonSecure);
                }
                else
                {
                    bool timeChanged = false;
                    bool dateChanged = false;

                    if (SupportData.InternalOffset != newData.InternalOffset)
                    {
                        if (SupportData.DeviceDateTime.Hour != newData.DeviceDateTime.Hour ||
                            SupportData.DeviceDateTime.Minute != newData.DeviceDateTime.Minute ||
                            SupportData.DeviceDateTime.Second != newData.DeviceDateTime.Second)
                        {
                            timeChanged = true;
                        }
                        if (SupportData.DeviceDateTime.Year != newData.DeviceDateTime.Year ||
                            SupportData.DeviceDateTime.Month != newData.DeviceDateTime.Month ||
                            SupportData.DeviceDateTime.Day != newData.DeviceDateTime.Day)
                        {
                            dateChanged = true;
                        }
                    }

                    SupportData.TimeSource = newData.TimeSource;
                    SupportData.RtcFailure = newData.RtcFailure;
                    SupportData.InternalOffset = newData.InternalOffset;

                    if (timeChanged)
                    {
                        SendUnsolicitedReport((COMMAND_CLASS_TIME_V3.TIME_REPORT)SupportData, NodeTag.Empty);
                    }

                    if (dateChanged)
                    {
                        SendUnsolicitedReport((COMMAND_CLASS_TIME_V3.DATE_REPORT)SupportData, NodeTag.Empty);
                    }
                }

                // safety mechanism: make sure that trigger flag is still false
                SupportData.TriggerTimeGet = false;

                SupportDelegates?.DeviceDataUpdate?.Invoke(this);
            }
        }

        private void SendTimeGet(ushort destinationNodeId, bool forceNonSecure)
        {
            // Do not send if device is not included
            if (_network.NodeTag == NodeTag.Empty || ReportDevice == null)
            {
                return;
            }

            ZWave.Enums.SecuritySchemes scheme = forceNonSecure
                ? ZWave.Enums.SecuritySchemes.NONE
                : ReportDevice.Network.GetHighestSecurityScheme();

            byte[] command = new COMMAND_CLASS_TIME_V3.TIME_GET();
            NodeTag destinationNodeTag = new NodeTag(destinationNodeId);

            // SendCommand sends asynchronously without a completion callback: the frame is only queued here
            SendCommand(command, destinationNodeTag, scheme);

            LogToHost(LogLevel.Info, string.Format("TIME_GET to NodeId {0} (scheme {1}) queued", destinationNodeId, scheme));

            if (Version >= 3 && scheme != ReportDevice.Network.GetHighestSecurityScheme())
            {
                // CC:008A.03.00.41.001: a Time Report answering below the highest granted scheme is ignored
                LogToHost(LogLevel.Info, string.Format(
                    "TIME_GET uses scheme {0} below the highest granted scheme {1}: a Time Report received with scheme {0} is ignored, so the time does not sync",
                    scheme, ReportDevice.Network.GetHighestSecurityScheme()));
            }
        }

        public override void StartEmulation()
        {
            SupportData.InternalOffset = TimeSpan.Zero;

            if (SupportData.InitOnEmulationStart)
            {
                SupportData.InternalOffset = SupportData.InitialDateTime - DateTime.Now;
            }
            SupportDelegates?.DeviceDataUpdate?.Invoke(this);
        }
    }

    public class TimeSupportData : CommandClassSupportData
    {
        public TimeSpan InternalOffset = TimeSpan.Zero;

        [ParameterSeparator(1, "Initialize Clock at Startup")]
        [CustomDataParameter(1, "Date / Time", CommandClassesImpl.UiControl.DateTimePicker, CommandClassesImpl.InputType.none, EditType.Config)]
        public DateTime InitialDateTime { get; set; } = DateTime.Now;

        [CustomDataParameter(1, "Initialize on Startup", CommandClassesImpl.UiControl.CheckBox, CommandClassesImpl.InputType.Boolean, EditType.Config)]
        public bool InitOnEmulationStart { get; set; } = false;


        [JsonIgnore]
        [ParameterSeparator(1, "Runtime Data")]
        [CustomDataParameter(1, "Date / Time", CommandClassesImpl.UiControl.DateTimePicker, CommandClassesImpl.InputType.none, EditType.Edit)]
        public DateTime DeviceDateTime
        {
            get { return DateTime.Now.Add(InternalOffset); }
            set { InternalOffset = value - DateTime.Now; } 
        }

        [CustomDataParameter(3, "Time Source", CommandClassesImpl.UiControl.ListComboBox, CommandClassesImpl.InputType.Enum, EditType.Config | EditType.Edit, typeof(TimeSource))]
        public TimeSource TimeSource { get; set; } = TimeSource.ZWave;

        [CustomDataParameter(1, "RTC Failure", CommandClassesImpl.UiControl.CheckBox, CommandClassesImpl.InputType.Boolean, EditType.Config | EditType.Edit)]
        public bool RtcFailure { get; set; } = false;


        [ParameterSeparator(1, "Sync Time")]
        [CustomDataParameter(1, "Destination Node ID", CommandClassesImpl.UiControl.TextBox, CommandClassesImpl.InputType.Int_0_4095, EditType.View | EditType.Edit)]
        public ushort DestinationNodeId { get; set; } = 1;

        [CustomDataParameter(1, "Force sending non-securely", CommandClassesImpl.UiControl.CheckBox, CommandClassesImpl.InputType.Boolean, EditType.View | EditType.Edit)]
        public bool ForceNonSecure { get; set; } = false;

        [CustomDataParameterEventTrigger]
        [CustomDataParameter(1, "Trigger Time Get", CommandClassesImpl.UiControl.Button, CommandClassesImpl.InputType.Boolean, EditType.View | EditType.Edit)]
        public bool TriggerTimeGet { get; set; } = false;


        public static implicit operator COMMAND_CLASS_TIME_V3.TIME_REPORT(TimeSupportData data)
        {
            COMMAND_CLASS_TIME_V3.TIME_REPORT rpt = new COMMAND_CLASS_TIME_V3.TIME_REPORT();
            rpt.properties1.rtcFailure = data.RtcFailure ? (byte)1 : (byte)0;
            rpt.properties1.timeSource = (byte)data.TimeSource;
            rpt.properties1.hourLocalTime = (byte)data.DeviceDateTime.Hour;
            rpt.minuteLocalTime = (byte)data.DeviceDateTime.Minute;
            rpt.secondLocalTime = (byte)data.DeviceDateTime.Second;
            return rpt;
        }

        public static implicit operator COMMAND_CLASS_TIME_V3.DATE_REPORT(TimeSupportData data)
        {
            COMMAND_CLASS_TIME_V3.DATE_REPORT rpt = new COMMAND_CLASS_TIME_V3.DATE_REPORT();
            rpt.year = Tools.GetBytes((UInt16)data.DeviceDateTime.Year);
            rpt.month = (byte)data.DeviceDateTime.Month;
            rpt.day = (byte)data.DeviceDateTime.Day;
            return rpt;
        }

        public static implicit operator COMMAND_CLASS_TIME_V3.TIME_OFFSET_REPORT(TimeSupportData data)
        {
            // Do not return any offest info (not implemented, and handled as CC:008A.02.05.13.001, which means another source is used to get these information)

            COMMAND_CLASS_TIME_V3.TIME_OFFSET_REPORT rpt = new COMMAND_CLASS_TIME_V3.TIME_OFFSET_REPORT();
            return rpt;
        }
    }

    public enum TimeSource
    {
        [Description("Z-Wave")]
        ZWave = 0,
        [Description("GPS / Satellite Nav")]
        GPS_SatelliteNav = 1,
        [Description("Wi-Fi / Internet")]
        WiFi_Internet = 2,
        [Description("RESERVED")]
        Reserved = 3
    }
}
