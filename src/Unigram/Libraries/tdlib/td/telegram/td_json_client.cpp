//
// Copyright Aliaksei Levin (levlam@telegram.org), Arseny Smirnov (arseny30@gmail.com) 2014-2026
//
// Distributed under the Boost Software License, Version 1.0. (See accompanying
// file LICENSE_1_0.txt or copy at http://www.boost.org/LICENSE_1_0.txt)
//
#include "td/telegram/td_json_client.h"

#include "td/telegram/Client.h"
#include "td/telegram/ClientJson.h"

#include "td/utils/Slice.h"

int td_create_client_id() {
  return td::json_create_client_id();
}

void td_send(int client_id, unsigned long long request_id, const char *request) {
  td::json_send(client_id, request_id, td::Slice(request == nullptr ? "" : request));
}

const char *td_receive(double timeout, int *client_id, unsigned long long *request_id) {
  return td::json_receive(timeout, client_id, request_id);
}

const char *td_execute(const char *request) {
  return td::json_execute(td::Slice(request == nullptr ? "" : request));
}

void td_set_log_message_callback(int max_verbosity_level, td_log_message_callback_ptr callback) {
  td::ClientManager::set_log_message_callback(max_verbosity_level, callback);
}
