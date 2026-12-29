package com.retele.chat;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * Thread-safe representation of a live poll within a chat room.
 */
public class Poll {
    private final int id;
    private final String roomName;
    private final String creator;
    private final String question;
    private final List<String> options;
    private final Map<String, Integer> votesByUser = new HashMap<>();

    public Poll(int id, String roomName, String creator, String question, List<String> options) {
        this.id = id;
        this.roomName = roomName;
        this.creator = creator;
        this.question = question;
        this.options = List.copyOf(options);
    }

    public int getId() {
        return id;
    }

    public String getRoomName() {
        return roomName;
    }

    public String getCreator() {
        return creator;
    }

    public String getQuestion() {
        return question;
    }

    public int getOptionCount() {
        return options.size();
    }

    public synchronized boolean castVote(String username, int optionIndex) {
        if (optionIndex < 0 || optionIndex >= options.size()) {
            return false;
        }
        votesByUser.put(username.toLowerCase(Locale.ROOT), optionIndex);
        return true;
    }

    public synchronized Integer getUserVote(String username) {
        return votesByUser.get(username.toLowerCase(Locale.ROOT));
    }

    /**
     * Serializes the poll state into a wire-ready POLL_UPDATE line:
     * POLL_UPDATE|id|room|creator|question|totalVotes|optCount|opt0|votes0|opt1|votes1|...
     */
    public synchronized String toUpdatePacket() {
        int[] counts = new int[options.size()];
        for (int choice : votesByUser.values()) {
            if (choice >= 0 && choice < counts.length) {
                counts[choice]++;
            }
        }
        List<String> fields = new ArrayList<>(7 + options.size() * 2);
        fields.add("POLL_UPDATE");
        fields.add(String.valueOf(id));
        fields.add(roomName);
        fields.add(creator);
        fields.add(question);
        fields.add(String.valueOf(votesByUser.size()));
        fields.add(String.valueOf(options.size()));
        for (int i = 0; i < options.size(); i++) {
            fields.add(options.get(i));
            fields.add(String.valueOf(counts[i]));
        }
        return Protocol.encode(fields);
    }
}
