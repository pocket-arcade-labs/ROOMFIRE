package com.pocketarcade.roomfire;

import android.app.Activity;
import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.RouteInfo;
import java.net.InetAddress;

/**
 * Android sends through the network that has the internet. On a Wi-Fi without it that is the phone's mobile
 * connection, and from there no other phone in the room is reached. So while a room is open the game's traffic is
 * tied to the network the room is on. Where that is Android's own choice, as usual, nothing is done. Called from C#.
 */
public final class RoomNetwork {
    private RoomNetwork() {}

    /** Before the game's sockets open. Returns which network the game was tied to, or an empty text. */
    public static String use(Activity activity, String address) throws Exception {
        ConnectivityManager networks = (ConnectivityManager) activity.getSystemService(Context.CONNECTIVITY_SERVICE);
        InetAddress room = InetAddress.getByName(address); // digits: nothing is looked up
        if (has(networks, networks.getActiveNetwork(), room)) return "";
        for (Network network : networks.getAllNetworks()) {
            // A host on its own hotspot finds none here, and needs none.
            if (has(networks, network, room) && networks.bindProcessToNetwork(network))
                return "network " + network;
        }
        return "";
    }

    /** After the room: Android chooses again. */
    public static void leave(Activity activity) {
        ((ConnectivityManager) activity.getSystemService(Context.CONNECTIVITY_SERVICE)).bindProcessToNetwork(null);
    }

    private static boolean has(ConnectivityManager networks, Network network, InetAddress address) {
        LinkProperties link = network == null ? null : networks.getLinkProperties(network);
        if (link == null) return false;
        for (RouteInfo route : link.getRoutes())
            if (!route.isDefaultRoute() && route.matches(address)) return true;
        return false;
    }
}
