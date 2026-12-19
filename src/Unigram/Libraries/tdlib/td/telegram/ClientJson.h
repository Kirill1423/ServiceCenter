//
// Copyright Aliaksei Levin (levlam@telegram.org), Arseny Smirnov (arseny30@gmail.com) 2014-2026
//
// Distributed under the Boost Software License, Version 1.0. (See accompanying
// file LICENSE_1_0.txt or copy at http://www.boost.org/LICENSE_1_0.txt)
//
#pragma once

#include "td/telegram/Client.h"

#include "td/utils/Slice.h"

namespace td {

int json_create_client_id();

void json_send(int client_id, unsigned long long request_id, Slice request);

const char *json_receive(double timeout, int *client_id, unsigned long long *request_id);

const char *json_execute(Slice request);

}  // namespace td
