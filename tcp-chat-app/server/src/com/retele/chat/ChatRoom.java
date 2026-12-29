package com.retele.chat;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Deque;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Thread-safe chat room holding active members, recent message history, and live polls.
 */
public class ChatRoom {
    public static final int MAX_HISTORY = 20;

    public record HistoryEntry(String timestamp, String sender, String text) {}

    private final String name;
    private final Set<ClientHandler> members = ConcurrentHashMap.newKeySet();
    private final Map<Integer, Poll> polls = Collections.synchronizedMap(new LinkedHashMap<>());
    private final Deque<HistoryEntry> history = new ArrayDeque<>(MAX_HISTORY);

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

    public void broadcast(String packet) {
        for (ClientHandler member : members) {
            member.sendLine(packet);
        }
    }

    public void recordMessage(String timestamp, String sender, String text) {
        synchronized (history) {
            while (history.size() >= MAX_HISTORY) {
                history.removeFirst();
            }
            history.addLast(new HistoryEntry(timestamp, sender, text));
        }
    }

    public List<HistoryEntry> getHistorySnapshot() {
        synchronized (history) {
            return new ArrayList<>(history);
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
