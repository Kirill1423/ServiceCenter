//
// Copyright Aliaksei Levin (levlam@telegram.org), Arseny Smirnov (arseny30@gmail.com) 2014-2026
//
// Distributed under the Boost Software License, Version 1.0. (See accompanying
// file LICENSE_1_0.txt or copy at http://www.boost.org/LICENSE_1_0.txt)
//
#include "td/telegram/ClientJson.h"

#include "td/telegram/td_api.h"
#include "td/telegram/td_api_json.h"

#include "td/utils/common.h"
#include "td/utils/JsonBuilder.h"
#include "td/utils/port/thread_local.h"
#include "td/utils/SliceBuilder.h"
#include "td/utils/StackAllocator.h"
#include "td/utils/StringBuilder.h"
#include "td/utils/utf8.h"

#include <utility>

namespace td {

static td_api::object_ptr<td_api::Function> get_return_error_function(Slice error_message) {
  auto error = td_api::make_object<td_api::error>(400, error_message.str());
  return td_api::make_object<td_api::testReturnError>(std::move(error));
}

static std::pair<td_api::object_ptr<td_api::Function>, string> to_request(Slice request) {
  auto request_str = request.str();
  auto r_json_value = json_decode(request_str);
  if (r_json_value.is_error()) {
    return {get_return_error_function(PSLICE()
                                      << "Failed to parse request as JSON object: " << r_json_value.error().message()),
            string()};
  }
  auto json_value = r_json_value.move_as_ok();
  if (json_value.type() != JsonValue::Type::Object) {
    return {get_return_error_function("Expected a JSON object"), string()};
  }

  string extra;
  if (json_value.get_object().has_field("@extra")) {
    extra = json_encode<string>(json_value.get_object().extract_field("@extra"));
  }

  td_api::object_ptr<td_api::Function> func;
  auto status = from_json(func, std::move(json_value));
  if (status.is_error()) {
    return {get_return_error_function(PSLICE() << "Failed to parse JSON object as TDLib request: " << status.message()),
            std::move(extra)};
  }
  return std::make_pair(std::move(func), std::move(extra));
}

static TD_THREAD_LOCAL string *current_output;

static const char *store_response(const td_api::Object &object) {
  if (object.get_id() == td_api::error::ID) {
    const auto &error = static_cast<const td_api::error &>(object);
    if (!check_utf8(error.message_)) {
      return store_response(td_api::error(error.code_, "Strings must be encoded in UTF-8"));
    }
  }
  auto buf = StackAllocator::alloc(1 << 18);
  JsonBuilder jb(StringBuilder(buf.as_slice(), true), -1);
  jb.enter_value() << ToJson(object);
  auto slice = jb.string_builder().as_cslice();
  CHECK(!slice.empty() && slice.back() == '}');

  init_thread_local<string>(current_output);
  current_output->assign(slice.data(), slice.size());
  return current_output->c_str();
}

static ClientManager *get_manager() {
  return ClientManager::get_manager_singleton();
}

int json_create_client_id() {
  return static_cast<int>(get_manager()->create_client_id());
}

void json_send(int client_id, unsigned long long request_id, Slice request) {
  auto parsed_request = to_request(request);
  get_manager()->send(client_id, request_id, std::move(parsed_request.first));
}

const char *json_receive(double timeout, int *client_id, unsigned long long *request_id) {
  auto response = get_manager()->receive(timeout);
  if (!response.object) {
    return nullptr;
  }

  *client_id = response.client_id;
  *request_id = response.request_id;
  return store_response(*response.object);
}

const char *json_execute(Slice request) {
  auto parsed_request = to_request(request);
  return store_response(*ClientManager::execute(std::move(parsed_request.first)));
}

}  // namespace td
