using System;
using System.Collections.Generic;
using BepInEx;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed class VehicleLiftInput : IDisposable
{
    private const byte EventCode = 174;
    private const string Protocol = "hongliyuu.roomtools.vehicleLift.1";
    private const float SendInterval = 0.12f;
    private const float InputTimeout = 0.6f;
    private readonly VehicleRules rules;
    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private readonly Dictionary<int, (Room Room, ItemVehicle Vehicle, int Direction, float Expires)> remote = new();
    private ItemVehicle? localVehicle;
    private int localDirection;
    private int sentVehicle;
    private int sentDirection;
    private int sentHost;
    private float nextSend;

    internal VehicleLiftInput(VehicleRules rules) => this.rules = rules;

    internal void Install() => client.EventReceived += Receive;

    public void Dispose() => client.EventReceived -= Receive;

    internal void Read(bool canRead)
    {
        localVehicle = null;
        localDirection = 0;
        var room = RoomControls.CurrentRoom;
        bool localAuthority = room == null || room == RoomControls.HostRoom;
        if (canRead && rules.Available && SceneItems.CanRead && (!localAuthority || rules.DrivingLift.Value))
        {
            var input = UnityInput.Current;
            bool rise = input.GetKey(KeyCode.Space);
            bool descend = input.GetKey(KeyCode.LeftControl) || input.GetKey(KeyCode.RightControl);
            if (rise != descend)
            {
                var player = SemiFunc.PlayerAvatarLocal();
                var vehicle = ItemVehicle.GetVehicleForPlayer(player);
                if (player && vehicle && Driver(vehicle) == player && PlayerRoster.GetLife(player) == PlayerLife.Alive)
                {
                    localVehicle = vehicle;
                    localDirection = rise ? 1 : -1;
                }
            }
        }

        if (localAuthority || room == null)
        {
            sentVehicle = sentDirection = sentHost = 0;
            return;
        }

        var view = localVehicle ? localVehicle.GetComponent<PhotonView>() : null;
        int vehicleId = view ? view.ViewID : 0;
        int host = room.MasterClientId;
        float now = Time.unscaledTime;
        int direction = vehicleId > 0 ? localDirection : 0;
        if (direction == 0 && (sentDirection == 0 || host != sentHost))
        {
            sentVehicle = sentDirection = sentHost = 0;
            return;
        }
        if (direction != 0 && direction == sentDirection && vehicleId == sentVehicle && host == sentHost && now < nextSend)
            return;
        if (!PhotonNetwork.RaiseEvent(EventCode, new object[] { Protocol, vehicleId > 0 ? vehicleId : sentVehicle, direction },
            new RaiseEventOptions { Receivers = ReceiverGroup.MasterClient }, SendOptions.SendReliable))
            return;
        sentVehicle = vehicleId;
        sentDirection = direction;
        sentHost = host;
        nextSend = now + SendInterval;
    }

    internal int DirectionFor(ItemVehicle vehicle)
    {
        if (!rules.DrivingLift.Value || !SceneItems.CanMoveItems)
            return 0;
        var driver = Driver(vehicle);
        if (!driver || PlayerRoster.GetLife(driver) != PlayerLife.Alive)
            return 0;
        if (vehicle == localVehicle && driver == SemiFunc.PlayerAvatarLocal())
            return localDirection;
        if (!driver.photonView || !remote.TryGetValue(driver.photonView.OwnerActorNr, out var input)
            || input.Vehicle != vehicle || Time.unscaledTime >= input.Expires || input.Room != RoomControls.HostRoom)
            return 0;
        return input.Room.GetPlayer(driver.photonView.OwnerActorNr, false) is { IsInactive: false } ? input.Direction : 0;
    }

    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] { Length: 3 } message
            || message[0] is not string protocol || protocol != Protocol
            || message[1] is not int vehicleId || vehicleId <= 0 || message[2] is not int direction || direction is < -1 or > 1
            || !rules.DrivingLift.Value || RoomControls.HostRoom is not { } room || !SceneItems.CanMoveItems
            || room.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false })
            return;
        var view = PhotonView.Find(vehicleId);
        if (!view || !view.TryGetComponent<ItemVehicle>(out var vehicle))
            return;
        var driver = Driver(vehicle);
        if (!driver || !driver.photonView || driver.photonView.OwnerActorNr != data.Sender)
            return;
        if (direction == 0)
            remote.Remove(data.Sender);
        else
            remote[data.Sender] = (room, vehicle, direction, Time.unscaledTime + InputTimeout);
    }

    internal void Reset()
    {
        localVehicle = null;
        localDirection = sentVehicle = sentDirection = sentHost = 0;
        remote.Clear();
    }

    private static PlayerAvatar? Driver(ItemVehicle vehicle) => vehicle.isActiveAndEnabled
        && vehicle.seats is { Length: > 0 } seats ? seats[0].seatedPlayer : null;
}
