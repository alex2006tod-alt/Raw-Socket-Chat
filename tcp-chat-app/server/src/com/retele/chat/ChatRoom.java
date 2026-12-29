package com.retele.chat;

import java.util.ArrayList;
import java.util.Collection;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Thread-safe chat room holding active members and live polls.
 */
public class ChatRoom {
    private final String name;
    private final Set<ClientHandler> members = ConcurrentHashMap.newKeySet();
    private final Map<Integer, Poll> polls = Collections.synchronizedMap(new LinkedHashMap<>());

    public ChatRoom(String name) {
        this.name = name;
    }

    public String getName() {
        return name;
    }

    public void addMember(ClientHandler client) {
        members.add(client);
    }

    public void removeMember(ClientHandler client) {
        members.remove(client);
    }

    public int getMemberCount() {
        return members.size();
    }

    public Collection<ClientHandler> getMembersSnapshot() {
        return new ArrayList<>(members);
    }

    public void broadcast(String packet) {
        for (ClientHandler member : members) {
            member.sendLine(packet);
        }
    }

    public void addPoll(Poll poll) {
        synchronized (polls) {
            polls.put(poll.getId(), poll);
        }
    }

    public Poll getPoll(int pollId) {
        synchronized (polls) {
            return polls.get(pollId);
        }
    }

    public List<Poll> getPollsSnapshot() {
        synchronized (polls) {
            return new ArrayList<>(polls.values());
        }
    }
}
